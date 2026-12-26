// Linuxで動かすための部分。画面(X11)、音、自動起動、二重起動の防止、更新
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Linux
{
    public static readonly bool On = Path.DirectorySeparatorChar == '/';

    [DllImport("libc", SetLastError = true)] static extern int open(string path, int flags, int mode);
    [DllImport("libc", SetLastError = true)] static extern int flock(int fd, int operation);

    // ---- 二重起動 ----

    static string ShowFile { get { return Path.Combine(Config.Folder, "show"); } }

    // 先に動いている時計があれば、手前に出すように頼んで false を返す
    public static bool First(bool wait)
    {
        Directory.CreateDirectory(Config.Folder);
        int fd = open(Path.Combine(Config.Folder, "lock"), 0x42 | 0x80000, 0x180); // O_RDWR|O_CREAT|O_CLOEXEC
        for (int i = 0; ; i++)
        {
            if (flock(fd, 2 | 4) == 0) { File.Delete(ShowFile); return true; }
            if (!wait || i > 100) break;
            Thread.Sleep(100); // 更新の直後は、古い時計が終わるのを待つ
        }
        File.WriteAllText(ShowFile, "");
        return false;
    }

    public static bool AskedToShow()
    {
        if (!File.Exists(ShowFile)) return false;
        File.Delete(ShowFile);
        return true;
    }

    // ---- 外部のコマンド ----

    public static Icon AppIcon() { return new Icon(typeof(Linux).Assembly.GetManifestResourceStream("app.ico")); }

    // Monoの部品は、標準では古いWindowsの色になる。明るい灰色に替える(替えられない版のMonoでは、そのまま使う)
    public static void Colors()
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        System.Windows.Forms.Screen.PrimaryScreen.ToString();   // Monoが自分の色を決め終えてから替える
        SystemColors.Control.ToArgb();
        List<Array> tables = new List<Array>();
        foreach (string[] n in new[] { new[] { "System.Drawing.KnownColors", "ArgbValues" }, new[] { "System.Drawing.KnownColorTable", "s_colorTable" } })
        {
            Type t = typeof(Color).Assembly.GetType(n[0]);
            System.Reflection.FieldInfo f = t == null ? null : t.GetField(n[1], all);
            Array v = f == null ? null : f.GetValue(null) as Array;
            if (v != null) tables.Add(v);
        }
        Dictionary<KnownColor, int> c = new Dictionary<KnownColor, int>
        {
            { KnownColor.Control, 0xf3f4f6 }, { KnownColor.ControlLight, 0xe6e8ec }, { KnownColor.ControlLightLight, 0xffffff }, { KnownColor.ControlDark, 0xb4b9c1 }, { KnownColor.ControlDarkDark, 0x868c96 },
            { KnownColor.ControlText, 0x1d2129 }, { KnownColor.Highlight, 0x2f7de1 }, { KnownColor.HighlightText, 0xffffff }, { KnownColor.Menu, 0xffffff }, { KnownColor.GrayText, 0x8a9099 },
            { KnownColor.ButtonFace, 0xf3f4f6 }, { KnownColor.ButtonHighlight, 0xffffff }, { KnownColor.ButtonShadow, 0xb4b9c1 }, { KnownColor.ScrollBar, 0xe6e8ec }
        };
        foreach (Array v in tables)
            foreach (KeyValuePair<KnownColor, int> k in c)
            {
                uint argb = 0xff000000 | (uint)k.Value;
                if (v is uint[]) ((uint[])v)[(int)k.Key] = argb; else if (v is int[]) ((int[])v)[(int)k.Key] = unchecked((int)argb);
            }
    }

    static HashSet<string> installed;
    public static bool HasFont(string name)
    {
        if (installed == null)
            using (System.Drawing.Text.InstalledFontCollection c = new System.Drawing.Text.InstalledFontCollection()) installed = new HashSet<string>(c.Families.Select(f => f.Name));
        return installed.Contains(name);
    }

    // Monoは通信相手を確かめるための証明書を自分で持つ。用意されていない環境(Ubuntu 26.04など)では、OSの証明書を利用者の分として読み込む
    public static void Certificates()
    {
        const string source = "/etc/ssl/certs/ca-certificates.crt";
        string machine = "/usr/share/.mono/certs/Trust", stamp = Path.Combine(Config.Folder, "certificates");
        if (Directory.Exists(machine) && Directory.EnumerateFiles(machine).Any() || !File.Exists(source)) return;
        if (File.Exists(stamp) && File.GetLastWriteTimeUtc(stamp) >= File.GetLastWriteTimeUtc(source)) return;
        // Monoの版によって使う置き場所が2つあるので、両方に入れる(cert-sync コマンドと同じ)
        System.Reflection.Assembly mono = System.Reflection.Assembly.Load("Mono.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=0738eb9f132ed756");
        Type manager = mono.GetType("Mono.Security.X509.X509StoreManager"), certificate = mono.GetType("Mono.Security.X509.X509Certificate");
        List<object> stores = new List<object>();
        foreach (string name in new[] { "CurrentUser", "NewCurrentUser" })
        {
            System.Reflection.PropertyInfo p = manager.GetProperty(name);
            if (p != null) { object m = p.GetValue(null, null); stores.Add(m.GetType().GetProperty("TrustedRoot").GetValue(m, null)); }
        }
        foreach (string part in File.ReadAllText(source).Split(new[] { "-----BEGIN CERTIFICATE-----" }, StringSplitOptions.RemoveEmptyEntries))
        {
            int end = part.IndexOf("-----END", StringComparison.Ordinal);
            if (end <= 0) continue;
            object c = Activator.CreateInstance(certificate, new object[] { Convert.FromBase64String(part.Substring(0, end)) });
            foreach (object store in stores) store.GetType().GetMethod("Import", new[] { certificate }).Invoke(store, new[] { c });
        }
        Directory.CreateDirectory(Config.Folder);
        File.WriteAllText(stamp, "");
    }

    static string Quote(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

    public static Process Start(string name, params string[] arguments)
    {
        return Process.Start(new ProcessStartInfo(name, string.Join(" ", arguments.Select(Quote))) { UseShellExecute = false });
    }

    public static void Notify(string title, string text)
    {
        try { Start("notify-send", "-i", "watchapp", "-a", title, "--", title, text); }
        catch (Win32Exception) { } // 知らせを出す仕組みがない環境
    }

    // ---- 音 ----

    static readonly object soundLock = new object();
    static Process player;
    static int soundId;

    public static void Play(byte[] wave, bool loop)
    {
        StopSound();
        string file = Path.Combine(Config.Folder, "sound.wav");
        Directory.CreateDirectory(Config.Folder);
        File.WriteAllBytes(file, wave);
        int me = soundId;
        new Thread(delegate()
        {
            do
            {
                Stopwatch w = Stopwatch.StartNew();
                Process p = null;
                lock (soundLock)
                {
                    if (me != soundId) return;
                    foreach (string name in new[] { "paplay", "pw-play", "aplay" })
                    {
                        try { p = player = Start(name, file); break; }
                        catch (Win32Exception) { }
                    }
                }
                if (p == null) return;
                p.WaitForExit();
                if (w.ElapsedMilliseconds < 500) Thread.Sleep(1000); // 音を出せないときに、何度も起動し直さない
            } while (loop);
        }) { IsBackground = true }.Start();
    }

    public static void StopSound()
    {
        lock (soundLock)
        {
            soundId++;
            if (player == null) return;
            try { if (!player.HasExited) player.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            player = null;
        }
    }

    // ---- 自動起動 ----

    static string Autostart
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "watchapp.desktop"); }
    }

    public static bool Startup
    {
        get { return File.Exists(Autostart); }
        set
        {
            if (!value) { File.Delete(Autostart); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(Autostart));
            File.WriteAllText(Autostart, "[Desktop Entry]\nType=Application\nName=時計ガジェット\nExec=watchapp\nIcon=watchapp\nTerminal=false\n");
        }
    }

    // ---- 更新 ----

    // 管理者の権限なしで更新できるように、新しい版は利用者のフォルダーに置く。watchapp コマンドが、新しいほうを起動する
    public static Process Install(string package)
    {
        string app = Path.Combine(Config.Folder, "app"), work = Path.Combine(Path.GetDirectoryName(package), "files"), old = app + ".old";
        if (Directory.Exists(work)) Directory.Delete(work, true);
        using (Process p = Start("dpkg-deb", "-x", package, work))
        {
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception("更新ファイルを開けませんでした。");
        }
        string files = Path.Combine(work, "usr/lib/watchapp");
        if (!File.Exists(Path.Combine(files, "WatchApp.exe")) || !File.Exists(Path.Combine(files, "version"))) throw new Exception("更新ファイルの中身が正しくありません。");
        if (Directory.Exists(old)) Directory.Delete(old, true);
        if (Directory.Exists(app)) Directory.Move(app, old);
        Directory.Move(files, app);
        if (Directory.Exists(old)) Directory.Delete(old, true);
        return Start("watchapp", "--wait");
    }
}

// 背景が透けて、枠のない窓。Monoの窓は透けないので、時計の窓だけはX11で直接つくる
public class Overlay : IDisposable
{
    const string X = "libX11.so.6", Shape = "libXext.so.6";
    [StructLayout(LayoutKind.Sequential)] struct VisualInfo { public IntPtr Visual, Id; public int Screen, Depth, Class; public UIntPtr R, G, B; public int Map, Bits; }
    [StructLayout(LayoutKind.Sequential)]
    struct Attributes
    {
        public IntPtr BackPixmap; public UIntPtr Back; public IntPtr BorderPixmap; public UIntPtr Border; public int BitGravity, WinGravity, Backing; public UIntPtr Planes, Pixel; public int SaveUnder;
        public IntPtr Events, NoPropagate; public int Override; public IntPtr Colormap, Cursor;
    }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public short X, Y; public ushort W, H; }
    [StructLayout(LayoutKind.Sequential)] struct PollFd { public int Fd; public short Events, Got; }

    // XEvent のうち使うもの(マウスの操作と、窓の出入り)。どれも先頭の並びが同じ
    [StructLayout(LayoutKind.Sequential)]
    struct Event
    {
        public int Type; public IntPtr Serial; public int Sent; public IntPtr Display, Window, Root, Sub, Time;
        public int X, Y, RootX, RootY, State, Button;
    }

    [DllImport(X)] static extern IntPtr XOpenDisplay(string name);
    [DllImport(X)] static extern int XCloseDisplay(IntPtr d);
    [DllImport(X)] static extern int XDefaultScreen(IntPtr d);
    [DllImport(X)] static extern IntPtr XRootWindow(IntPtr d, int screen);
    [DllImport(X)] static extern int XMatchVisualInfo(IntPtr d, int screen, int depth, int kind, out VisualInfo v);
    [DllImport(X)] static extern IntPtr XCreateColormap(IntPtr d, IntPtr w, IntPtr visual, int alloc);
    [DllImport(X)] static extern IntPtr XCreateWindow(IntPtr d, IntPtr parent, int x, int y, uint w, uint h, uint border, int depth, uint kind, IntPtr visual, UIntPtr mask, ref Attributes a);
    [DllImport(X)] static extern int XDestroyWindow(IntPtr d, IntPtr w);
    [DllImport(X)] static extern int XMapRaised(IntPtr d, IntPtr w);
    [DllImport(X)] static extern int XWithdrawWindow(IntPtr d, IntPtr w, int screen);
    [DllImport(X)] static extern int XMoveResizeWindow(IntPtr d, IntPtr w, int x, int y, uint width, uint height);
    [DllImport(X)] static extern IntPtr XCreateGC(IntPtr d, IntPtr w, UIntPtr mask, IntPtr values);
    [DllImport(X)] static extern IntPtr XCreateImage(IntPtr d, IntPtr visual, uint depth, int format, int offset, IntPtr data, uint w, uint h, int pad, int stride);
    [DllImport(X)] static extern int XPutImage(IntPtr d, IntPtr w, IntPtr gc, IntPtr image, int sx, int sy, int dx, int dy, uint width, uint height);
    [DllImport(X)] static extern int XFree(IntPtr p);
    [DllImport(X)] static extern int XFlush(IntPtr d);
    [DllImport(X)] static extern int XPending(IntPtr d);
    [DllImport(X)] static extern int XNextEvent(IntPtr d, IntPtr e);
    [DllImport(X)] static extern int XSendEvent(IntPtr d, IntPtr w, int propagate, IntPtr mask, IntPtr e);
    [DllImport(X)] static extern int XConnectionNumber(IntPtr d);
    [DllImport(X)] static extern IntPtr XInternAtom(IntPtr d, string name, int only);
    [DllImport(X)] static extern int XChangeProperty(IntPtr d, IntPtr w, IntPtr name, IntPtr type, int format, int mode, IntPtr[] data, int n);
    [DllImport(X)] static extern int XChangeProperty(IntPtr d, IntPtr w, IntPtr name, IntPtr type, int format, int mode, byte[] data, int n);
    [DllImport(X)] static extern IntPtr XGetSelectionOwner(IntPtr d, IntPtr name);
    [DllImport(X)] static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr root, out IntPtr child, out int x, out int y, out int wx, out int wy, out uint mask);
    [DllImport(X)] static extern IntPtr XCreateFontCursor(IntPtr d, uint shape);
    [DllImport(X)] static extern int XDefineCursor(IntPtr d, IntPtr w, IntPtr cursor);
    [DllImport(Shape)] static extern void XShapeCombineRectangles(IntPtr d, IntPtr w, int kind, int x, int y, Rect[] r, int n, int op, int order);
    [DllImport("libc")] static extern int poll(ref PollFd fd, UIntPtr n, int timeout);

    readonly IntPtr display, root, window, visual, gc, eventBuffer = Marshal.AllocHGlobal(256), arrow, sizing;
    readonly int screen;
    readonly Action wake;
    readonly ManualResetEvent pumped = new ManualResetEvent(true);
    volatile bool closed;
    IntPtr memory, image;
    int[] pixels;
    Size size;
    Rect[] shape = new Rect[0];
    bool? composited;
    bool resizeCursor, top;

    public event Action<int, Point, Point, bool> Pressed, Released; // ボタン、窓の中の位置、画面上の位置、Ctrlキー
    public event Action<Point> Dragged;
    public event Action FocusLost, Escape, Closing;
    public bool Shown { get; private set; }
    public static readonly Point Away = new Point(-30000, -30000);
    public Point Pointer = Away;    // 画面上の位置。時計から外れたら Away
    int held;

    IntPtr Atom(string name) { return XInternAtom(display, name, 0); }

    // wake は、操作があったときに別のスレッドから呼ばれる。画面のスレッドで Pump を呼ぶこと
    public Overlay(string title, Action wake)
    {
        this.wake = wake;
        display = XOpenDisplay(null);
        if (display == IntPtr.Zero) throw new Exception("画面に接続できません。デスクトップにログインした状態で起動してください。");
        screen = XDefaultScreen(display);
        root = XRootWindow(display, screen);
        VisualInfo v;
        if (XMatchVisualInfo(display, screen, 32, 4, out v) == 0) throw new Exception("この画面は、透ける窓に対応していません。");
        visual = v.Visual;
        Attributes a = new Attributes { Colormap = XCreateColormap(display, root, visual, 0), Events = (IntPtr)(1 | 4 | 8 | 0x10 | 0x20 | 0x40 | 0x8000 | 0x200000), BitGravity = 1 };
        // BackPixel, BorderPixel, BitGravity, EventMask, Colormap
        window = XCreateWindow(display, root, 0, 0, 1, 1, 0, 32, 1, visual, (UIntPtr)(2u | 8u | 0x10u | 0x800u | 0x2000u), ref a);
        gc = XCreateGC(display, window, UIntPtr.Zero, IntPtr.Zero);
        arrow = XCreateFontCursor(display, 68);
        sizing = XCreateFontCursor(display, 14);
        XDefineCursor(display, window, arrow);
        byte[] name = Encoding.UTF8.GetBytes(title), cls = Encoding.ASCII.GetBytes("watchapp\0WatchApp\0");
        XChangeProperty(display, window, Atom("_NET_WM_NAME"), Atom("UTF8_STRING"), 8, 0, name, name.Length);
        XChangeProperty(display, window, (IntPtr)67, (IntPtr)31, 8, 0, cls, cls.Length); // WM_CLASS
        Set("WM_PROTOCOLS", (IntPtr)4, Atom("WM_DELETE_WINDOW"));
        Set("_NET_WM_WINDOW_TYPE", (IntPtr)4, Atom("_NET_WM_WINDOW_TYPE_UTILITY"));
        Set("_MOTIF_WM_HINTS", Atom("_MOTIF_WM_HINTS"), (IntPtr)2, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); // 枠なし
        new Thread(Watch) { IsBackground = true }.Start();
    }

    void Set(string name, IntPtr type, params IntPtr[] data) { XChangeProperty(display, window, Atom(name), type, 32, 0, data, data.Length); }

    void Watch()
    {
        PollFd f = new PollFd { Fd = XConnectionNumber(display), Events = 1 };
        while (!closed)
        {
            pumped.WaitOne(1000);
            if (closed || poll(ref f, (UIntPtr)1, 500) <= 0) continue;
            pumped.Reset();
            wake();
        }
    }

    public void Pump()
    {
        if (closed) return;
        while (!closed && XPending(display) > 0)
        {
            XNextEvent(display, eventBuffer);
            Event e = (Event)Marshal.PtrToStructure(eventBuffer, typeof(Event));
            Point at = new Point(e.X, e.Y), on = new Point(e.RootX, e.RootY);
            bool control = (e.State & 4) != 0;
            if (e.Type == 2) { if (e.Button == 9 && Escape != null) Escape(); } // Esc キー
            else if (e.Type == 4) { Pointer = on; held++; if (Pressed != null) Pressed(e.Button, at, on, control); }
            else if (e.Type == 5) { Pointer = on; held = Math.Max(0, held - 1); if (Released != null) Released(e.Button, at, on, control); }
            else if (e.Type == 6) { Pointer = on; if (Dragged != null) Dragged(at); }
            else if (e.Type == 7) Pointer = on;
            else if (e.Type == 8) { if (held == 0) Pointer = Away; }
            else if (e.Type == 10) { if ((int)((long)e.Root & 0xffffffff) == 0 && FocusLost != null) FocusLost(); }
            else if (e.Type == 12) Put();
            else if (e.Type == 33 && Closing != null) Closing(); // Alt+F4 など
        }
        pumped.Set();
    }

    // 窓の管理役への頼みごと
    void Ask(string what, params long[] data)
    {
        IntPtr e = Marshal.AllocHGlobal(256);
        for (int i = 0; i < 256; i++) Marshal.WriteByte(e, i, 0);
        int p = IntPtr.Size;
        Marshal.WriteInt32(e, 0, 33);                       // ClientMessage
        Marshal.WriteIntPtr(e, 4 * p, window);
        Marshal.WriteIntPtr(e, 5 * p, Atom(what));
        Marshal.WriteInt32(e, 6 * p, 32);
        for (int i = 0; i < data.Length; i++) Marshal.WriteIntPtr(e, (7 + i) * p, (IntPtr)data[i]);
        XSendEvent(display, root, 0, (IntPtr)0x180000, e);
        Marshal.FreeHGlobal(e);
        XFlush(display);
    }

    // 常に手前に出すか
    public void Top(bool on)
    {
        top = on;
        if (Shown) Ask("_NET_WM_STATE", on ? 1 : 0, (long)Atom("_NET_WM_STATE_ABOVE"), 0, 1);
    }

    // ほかの画面に隠れているときに、いちばん手前へ
    public void Raise() { Ask("_NET_ACTIVE_WINDOW", 2, 0, 0); }

    public void Show(Rectangle r)
    {
        // 置き場所を窓の管理役に変えられないように、場所を指定済みと伝える(USPosition, USSize, PWinGravity=Static)。並びは XSizeHints と同じ
        IntPtr[] hint = new IntPtr[18];
        hint[0] = (IntPtr)(1 | 2 | 512);
        hint[1] = (IntPtr)r.X; hint[2] = (IntPtr)r.Y; hint[3] = (IntPtr)r.Width; hint[4] = (IntPtr)r.Height;
        hint[17] = (IntPtr)10;
        XChangeProperty(display, window, (IntPtr)40, (IntPtr)41, 32, 0, hint, hint.Length);
        List<IntPtr> state = new List<IntPtr> { Atom("_NET_WM_STATE_SKIP_TASKBAR"), Atom("_NET_WM_STATE_SKIP_PAGER"), Atom("_NET_WM_STATE_STICKY") };
        if (top) state.Add(Atom("_NET_WM_STATE_ABOVE"));
        Set("_NET_WM_STATE", (IntPtr)4, state.ToArray());
        Set("_NET_WM_DESKTOP", (IntPtr)6, (IntPtr)0xFFFFFFFFL);
        Set("_NET_WM_USER_TIME", (IntPtr)6, IntPtr.Zero); // 出すときに、入力中の画面から操作を奪わない
        XMoveResizeWindow(display, window, r.X, r.Y, (uint)Math.Max(1, r.Width), (uint)Math.Max(1, r.Height));
        XMapRaised(display, window);
        Shown = true;
        // 隠してすぐに出し直すと、上の指定が消されることがあるので、もう一度頼む
        Top(top);
        Ask("_NET_WM_STATE", 1, (long)Atom("_NET_WM_STATE_SKIP_TASKBAR"), (long)Atom("_NET_WM_STATE_SKIP_PAGER"), 1);
        Ask("_NET_WM_STATE", 1, (long)Atom("_NET_WM_STATE_STICKY"), 0, 1);
    }

    public void Hide()
    {
        Shown = false;
        Pointer = Away;
        XWithdrawWindow(display, window, screen);
        XFlush(display);
    }

    public void ResizeCursor(bool on)
    {
        if (on == resizeCursor) return;
        resizeCursor = on;
        XDefineCursor(display, window, on ? sizing : arrow);
    }

    // canvas は 32bppPArgb の中身
    public void Draw(IntPtr canvas, Rectangle r, int opacity)
    {
        int n = r.Width * r.Height;
        if (size != r.Size)
        {
            Free();
            memory = Marshal.AllocHGlobal(n * 4);
            pixels = new int[n];
            image = XCreateImage(display, visual, 32, 2, 0, memory, (uint)r.Width, (uint)r.Height, 32, r.Width * 4);
            size = r.Size;
        }
        Marshal.Copy(canvas, pixels, 0, n);
        bool now = XGetSelectionOwner(display, Atom("_NET_WM_CM_S" + screen)) != IntPtr.Zero;
        // 透けている所のクリックは後ろの画面に通す。重ね合わせの機能がない環境では、同じ形に窓を切り抜く
        int least = now ? 1 : 128;
        List<Rect> rows = new List<Rect>();
        for (int y = 0; y < r.Height; y++)
        {
            int from = y * r.Width, a = from, b = from + r.Width - 1;
            while (a <= b && (int)((uint)pixels[a] >> 24) < least) a++;
            while (b > a && (int)((uint)pixels[b] >> 24) < least) b--;
            if (a > b) continue;
            Rect line = new Rect { X = (short)(a - from), Y = (short)y, W = (ushort)(b - a + 1), H = 1 };
            if (rows.Count > 0)
            {
                Rect p = rows[rows.Count - 1];
                if (p.X == line.X && p.W == line.W && p.Y + p.H == y) { p.H++; rows[rows.Count - 1] = p; continue; }
            }
            rows.Add(line);
        }
        if (opacity < 100)
        {
            uint k = (uint)(opacity * 256 / 100);
            for (int i = 0; i < n; i++)
            {
                uint c = (uint)pixels[i];
                pixels[i] = (int)((((c >> 8) & 0xff00ff) * k & 0xff00ff00) | (((c & 0xff00ff) * k >> 8) & 0xff00ff));
            }
        }
        Marshal.Copy(pixels, 0, memory, n);
        XMoveResizeWindow(display, window, r.X, r.Y, (uint)r.Width, (uint)r.Height);
        if (composited != now || !rows.SequenceEqual(shape))
        {
            shape = rows.ToArray();
            XShapeCombineRectangles(display, window, 2, 0, 0, shape, shape.Length, 0, 3); // 操作を受ける形
            Rect[] all = now ? new[] { new Rect { W = 32767, H = 32767 } } : shape;
            XShapeCombineRectangles(display, window, 0, 0, 0, all, all.Length, 0, 3);     // 見える形
            composited = now;
        }
        Put();
    }

    // マウスのボタンがどこかで押されていれば、その位置
    public Point? Clicked()
    {
        IntPtr a, b; int x, y, wx, wy; uint mask;
        XQueryPointer(display, root, out a, out b, out x, out y, out wx, out wy, out mask);
        return (mask & 0x700) != 0 ? new Point(x, y) : (Point?)null;
    }

    void Put()
    {
        if (image == IntPtr.Zero) return;
        XPutImage(display, window, gc, image, 0, 0, 0, 0, (uint)size.Width, (uint)size.Height);
        XFlush(display);
    }

    void Free()
    {
        if (image == IntPtr.Zero) return;
        XFree(image); // 画素の領域は自分で確保したものなので、別に返す
        Marshal.FreeHGlobal(memory);
        image = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        pumped.Set();
        Shown = false;
        Free();
        XDestroyWindow(display, window);
        XFlush(display); // 見張りのスレッドが使っているので、接続は終了時に任せる
    }
}
