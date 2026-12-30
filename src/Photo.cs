// 「写真」デザインの背景。選んだ写真を縮めた写しを時計のフォルダーに置き、元の写真には触らない
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

// 写真のどこを見せるか。X と Y は 0(左・上)から 1(右・下)、Zoom は枠をちょうど覆う大きさを 1 とした倍率
public class PhotoCrop
{
    public double X = .5, Y = .5, Zoom = 1;
    public const double MaxZoom = 4;

    public void Fix()
    {
        X = Limit(X, 0, 1); Y = Limit(Y, 0, 1); Zoom = Limit(Zoom, 1, MaxZoom);
    }
    static double Limit(double v, double min, double max) { return v >= min ? Math.Min(max, v) : min; } // NaN も min にする
}

public static class Photo
{
    const int Largest = 2000, Small = 800;
    static Bitmap full, small;
    static bool loaded;
    public static int Version;          // 変わるたびに増える。描いた背景を使い回してよいかの目印
    public static Config Cfg = new Config();

    static string FileName { get { return Path.Combine(Config.Folder, "photo.jpg"); } }
    public static bool Has { get { Load(); return full != null; } }

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        if (!File.Exists(FileName)) return;
        try { Use(Read(FileName)); }
        catch (Exception) { } // 壊れていたら、写真なしとして扱う
    }

    static void Use(Bitmap b)
    {
        if (full != null) { full.Dispose(); small.Dispose(); }
        full = b;
        small = b == null ? null : Shrink(b, Small);
        loaded = true;
        Version++;
    }

    // ファイルをつかんだままにしないように、読み終えたら閉じる
    static Bitmap Read(string file)
    {
        byte[] data = File.ReadAllBytes(file);
        using (MemoryStream m = new MemoryStream(data))
        using (Image i = Decode(m))
        {
            Turn(i, data);
            return Shrink(i, Largest);
        }
    }

    static Image Decode(MemoryStream m)
    {
        try { return Image.FromStream(m); }
        catch (ArgumentException)
        {
            if (Linux.On) throw;
            m.Position = 0;
            return ByWindows(m);
        }
    }

    // iPhoneのHEICなど。Windowsに読む部品が入っていれば読める
    public static Image ByWindows(Stream s)
    {
        Assembly a = Assembly.Load("PresentationCore, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35");
        const string ns = "System.Windows.Media.Imaging.";
        Type decoder = a.GetType(ns + "BitmapDecoder"), option = a.GetType(ns + "BitmapCreateOptions"), cache = a.GetType(ns + "BitmapCacheOption");
        object d = decoder.GetMethod("Create", new[] { typeof(Stream), option, cache }).Invoke(null, new[] { s, Enum.ToObject(option, 0), Enum.Parse(cache, "OnLoad") });
        object frame = ((System.Collections.IEnumerable)decoder.GetProperty("Frames").GetValue(d, null)).Cast<object>().First();
        Type png = a.GetType(ns + "PngBitmapEncoder");
        object e = Activator.CreateInstance(png);
        ((System.Collections.IList)png.GetProperty("Frames").GetValue(e, null)).Add(frame);
        MemoryStream o = new MemoryStream();
        png.GetMethod("Save", new[] { typeof(Stream) }).Invoke(e, new object[] { o });
        o.Position = 0;
        return Image.FromStream(o);
    }

    // カメラが記録した向き(JPEGのEXIF)に合わせて回す。Monoの部品は向きを読めないので、自分で読む
    static void Turn(Image i, byte[] file)
    {
        RotateFlipType[] how = { 0, 0, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
        int k = Orientation(file);
        if (k > 1 && k < how.Length) i.RotateFlip(how[k]);
    }

    public static int Orientation(byte[] f)
    {
        if (f.Length < 4 || f[0] != 0xff || f[1] != 0xd8) return 1;
        for (int at = 2; at + 4 <= f.Length && f[at] == 0xff && f[at + 1] != 0xda; at += 2 + (f[at + 2] << 8 | f[at + 3]))
        {
            int t = at + 10; // ここから先の位置は、すべてこの場所から数える
            if (f[at + 1] != 0xe1 || t + 8 > f.Length || f[at + 4] != 'E' || f[at + 5] != 'x' || f[at + 6] != 'i' || f[at + 7] != 'f') continue;
            bool little = f[t] == 'I';
            Func<int, int> two = p => p < 0 || p + 2 > f.Length ? 0 : little ? f[p] | f[p + 1] << 8 : f[p] << 8 | f[p + 1];
            int list = t + (little ? two(t + 4) | two(t + 6) << 16 : two(t + 4) << 16 | two(t + 6));
            for (int i = 0, n = two(list); i < n; i++) if (two(list + 2 + i * 12) == 0x112) return two(list + 10 + i * 12);
        }
        return 1;
    }

    static Bitmap Shrink(Image i, int largest)
    {
        double k = Math.Min(1, (double)largest / Math.Max(i.Width, i.Height));
        Bitmap b = new Bitmap(Math.Max(1, (int)(i.Width * k)), Math.Max(1, (int)(i.Height * k)), PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.Clear(Color.White); // 透けている所のある画像
            Stretch(g, i, new Rectangle(0, 0, b.Width, b.Height), new RectangleF(0, 0, i.Width, i.Height));
        }
        return b;
    }

    static void Stretch(Graphics g, Image i, Rectangle to, RectangleF from)
    {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (ImageAttributes a = new ImageAttributes())
        {
            a.SetWrapMode(WrapMode.TileFlipXY); // 縁がにじまないように
            g.DrawImage(i, to, from.X, from.Y, from.Width, from.Height, GraphicsUnit.Pixel, a);
        }
    }

    // 写真を選ぶ。読めないときは例外を出し、前の写真をそのまま残す
    public static void Choose(string file)
    {
        Bitmap b;
        try { b = Read(file); }
        catch (Exception)
        {
            string x = Path.GetExtension(file).ToLowerInvariant();
            throw new Exception(x == ".heic" || x == ".heif"
                ? "このPCでは、HEIC形式(iPhoneの標準の形式)の写真を読めません。写真をJPEGで保存し直してから選んでください。"
                : "この写真は読み込めませんでした。JPEGかPNGの写真を選んでください。");
        }
        Directory.CreateDirectory(Config.Folder);
        string tmp = FileName + ".tmp";
        using (EncoderParameters q = new EncoderParameters(1))
        {
            q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
            b.Save(tmp, ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg"), q);
        }
        if (File.Exists(FileName)) File.Delete(FileName);
        File.Move(tmp, FileName);
        Cfg.PhotoAnalog = new PhotoCrop();
        Cfg.PhotoDigital = new PhotoCrop();
        Use(b);
    }

    public static void Remove()
    {
        if (File.Exists(FileName)) File.Delete(FileName);
        Use(null);
    }

    // 枠からはみ出して隠れている長さ。写真の点の数ではなく、枠と同じ単位
    public static SizeF Hidden(SizeF frame, PhotoCrop c)
    {
        if (!Has) return SizeF.Empty;
        double k = Math.Max(frame.Width / (double)full.Width, frame.Height / (double)full.Height) * c.Zoom;
        return new SizeF((float)(full.Width * k - frame.Width), (float)(full.Height * k - frame.Height));
    }

    // 形 p の中に写真を敷き、文字が読めるように少し暗くする
    public static void Fill(Graphics g, RectangleF r, GraphicsPath p, PhotoCrop c)
    {
        if (!Has)
        {
            // 写真を選ぶまでの仮の絵
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Draw.C(0x35507a), Draw.C(0xd98a6a), 80f)) g.FillPath(b, p);
        }
        else
        {
            float scale = g.Transform.Elements[0];
            int w = Math.Max(1, (int)Math.Ceiling(r.Width * scale)), h = Math.Max(1, (int)Math.Ceiling(r.Height * scale));
            Bitmap i = Math.Max(w, h) * c.Zoom <= Small * .75 ? small : full;
            double k = Math.Max(w / (double)i.Width, h / (double)i.Height) * c.Zoom;
            RectangleF from = new RectangleF((float)((i.Width - w / k) * c.X), (float)((i.Height - h / k) * c.Y), (float)(w / k), (float)(h / k));
            using (Bitmap part = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (Graphics q = Graphics.FromImage(part)) Stretch(q, i, new Rectangle(0, 0, w, h), from);
                using (TextureBrush t = new TextureBrush(part, WrapMode.TileFlipXY))
                {
                    t.TranslateTransform(r.X, r.Y);
                    t.ScaleTransform(1 / scale, 1 / scale);
                    g.FillPath(t, p);
                }
            }
        }
        using (Brush b = Draw.B(0, Cfg.PhotoDark * 255 / 100)) g.FillPath(b, p);
    }
}

// 写真を選び、見せる部分と暗さを決める画面
public class PhotoForm : Form
{
    readonly Gadget g;
    readonly PictureBox box;
    readonly TrackBar zoom, dark;
    readonly Label hint;
    readonly Button remove;
    readonly RadioButton round, wide;
    Point last;
    bool filling;

    bool Analog { get { return round.Checked; } }
    PhotoCrop Crop { get { return Analog ? g.Cfg.PhotoAnalog : g.Cfg.PhotoDigital; } }
    Face Face { get { return Faces.Get(Analog, 15); } }
    float Zoomed { get { return Math.Min((box.Width - 4) / Face.Unit.Width, (box.Height - 4) / Face.Unit.Height); } }

    public PhotoForm(Gadget gadget)
    {
        g = gadget;
        UI.Setup(this, "写真のデザイン", 460, 500);
        round = UI.At(this, new RadioButton { Text = "アナログ", Checked = g.Cfg.Analog }, 20, 14, 110, 28);
        wide = UI.At(this, new RadioButton { Text = "デジタル", Checked = !g.Cfg.Analog }, 140, 14, 110, 28);
        box = UI.At(this, new PictureBox { SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.FromArgb(226, 231, 236) }, 20, 48, 420, 250);
        hint = UI.Label(this, "", 20, 302, 420);
        UI.Label(this, "拡大", 20, 336, 60);
        zoom = UI.At(this, new TrackBar { Minimum = 100, Maximum = (int)(PhotoCrop.MaxZoom * 100), TickFrequency = 50, SmallChange = 5, LargeChange = 25 }, 80, 332, 360, 45);
        UI.Label(this, "暗さ", 20, 386, 60);
        dark = UI.At(this, new TrackBar { Minimum = 0, Maximum = 80, TickFrequency = 10, SmallChange = 2, LargeChange = 10, Value = g.Cfg.PhotoDark }, 80, 382, 360, 45);
        UI.Button(this, "写真を選ぶ...", 20, 446, 130, Choose);
        remove = UI.Button(this, "写真を外す", 160, 446, 120, delegate { Photo.Remove(); Fill(); g.Apply(); });
        Button close = UI.Button(this, "閉じる", 340, 446, 100, Close);
        CancelButton = close;

        round.CheckedChanged += delegate { Fill(); };
        zoom.ValueChanged += delegate { if (filling) return; Crop.Zoom = zoom.Value / 100.0; Changed(); };
        dark.ValueChanged += delegate { g.Cfg.PhotoDark = dark.Value; Changed(); };
        box.MouseDown += delegate(object s, MouseEventArgs e) { last = e.Location; };
        box.MouseMove += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Slide(e.X - last.X, e.Y - last.Y); last = e.Location; };
        FormClosed += delegate { g.Apply(); if (box.Image != null) box.Image.Dispose(); };
        Fill();
    }

    // 選んだデザインに合わせて、つまみと見本を直す
    void Fill()
    {
        filling = true;
        zoom.Value = (int)(Crop.Zoom * 100);
        filling = false;
        zoom.Enabled = remove.Enabled = Photo.Has;
        box.Cursor = Photo.Has ? Cursors.SizeAll : Cursors.Default;
        hint.Text = Photo.Has ? "写真を引くと、見せる部分を動かせます。" : "「写真を選ぶ」から、背景にする写真を選んでください。";
        Changed();
    }

    public void Slide(int dx, int dy)
    {
        SizeF hidden = Photo.Hidden(Analog ? new SizeF(184, 184) : new SizeF(314, 134), Crop);
        if (hidden.Width > .5) Crop.X -= dx / Zoomed / hidden.Width;
        if (hidden.Height > .5) Crop.Y -= dy / Zoomed / hidden.Height;
        Crop.Fix();
        Changed();
    }

    void Changed()
    {
        Photo.Version++;
        Image old = box.Image;
        View v = new View { Now = DateTime.Today.AddHours(10).AddMinutes(8).AddSeconds(36), Main = "10:08", Sec = g.Cfg.Seconds ? "36" : "", Seconds = g.Cfg.Seconds };
        v.Caption = DateTime.Today.ToString("yyyy年M月d日") + "(" + "日月火水木金土"[(int)DateTime.Today.DayOfWeek] + ")";
        v.ShortDate = DateTime.Today.ToString("M/d ") + "日月火水木金土"[(int)DateTime.Today.DayOfWeek];
        box.Image = Face.Render(v, Zoomed);
        if (old != null) old.Dispose();
        g.Redraw();
    }

    void Choose()
    {
        using (OpenFileDialog d = new OpenFileDialog { Title = "背景にする写真を選ぶ", Filter = "写真|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.heic;*.heif|すべてのファイル|*.*" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            Pick(d.FileName);
        }
    }

    public void Pick(string file)
    {
        Cursor = Cursors.WaitCursor;
        try { Photo.Choose(file); }
        catch (Exception x) { Cursor = Cursors.Default; MessageBox.Show(this, x.Message, "時計ガジェット", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        Cursor = Cursors.Default;
        g.Pick(Analog, 15);
        Fill();
        g.Apply();
    }
}
