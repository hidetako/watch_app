// 設定画面と、タイマー・アラームの小さな画面
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

static class UI
{
    static readonly float k = Scale();
    static float Scale() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96; }
    // Monoの数字の欄は、右寄せにすると中身が見えなくなる
    public static readonly HorizontalAlignment Right = Linux.On ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    public static int S(int v) { return (int)Math.Round(v * k); }

    public static void Setup(Form f, string title, int w, int h)
    {
        f.Text = title;
        f.AutoScaleMode = AutoScaleMode.None;
        f.Font = new Font(Linux.On ? "Noto Sans CJK JP" : "Yu Gothic UI", 10);
        f.ClientSize = new Size(S(w), S(h));
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = f.MinimizeBox = false;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.ShowInTaskbar = false;
        // 設定画面から開いた小さな画面のときも、ブラウザーなど別の画面に移ったら設定を手前に残さない
        f.FormClosed += delegate { Sound.StopTest(); };
        f.Deactivate += delegate { if (f.Owner is SettingsForm) f.Owner.TopMost = false; };
    }

    public static T At<T>(Control parent, T c, int x, int y, int w, int h) where T : Control
    {
        c.SetBounds(S(x), S(y), S(w), S(h));
        parent.Controls.Add(c);
        return c;
    }
    public static Label Label(Control p, string text, int x, int y, int w, int h = 24) { return At(p, new Label { Text = text, TextAlign = h > 30 ? ContentAlignment.TopLeft : ContentAlignment.MiddleLeft }, x, y, w, h); }
    public static Button Button(Control p, string text, int x, int y, int w, Action act)
    {
        Button b = At(p, new Button { Text = text, UseVisualStyleBackColor = true }, x, y, w, 32);
        b.Click += delegate { act(); };
        return b;
    }
    public static ComboBox Sounds(Control p, int x, int y, int value)
    {
        ComboBox c = At(p, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, x, y, 130, 28);
        c.Items.AddRange(Sound.Names);
        c.SelectedIndex = Math.Max(0, Math.Min(Sound.Names.Length - 1, value));
        return c;
    }
}

public class SettingsForm : Form
{
    readonly Gadget g;
    readonly Config cfg;
    readonly TabControl tabs = new TabControl();
    ListView alarms;
    ListBox feeds;
    TextBox status;
    TrackBar size, clear;
    Label sizeText;
    bool filling;

    public SettingsForm(Gadget gadget)
    {
        g = gadget;
        cfg = g.Cfg;
        UI.Setup(this, "時計ガジェットの設定", 660, 560);
        ShowInTaskbar = true;
        MinimizeBox = true;
        StartPosition = FormStartPosition.Manual;
        Icon = g.Icon;
        tabs.Dock = DockStyle.Fill;
        Controls.Add(tabs);
        Designs(Page("デザイン"));
        Look(Page("表示"));
        AlarmPage(Page("アラーム"));
        CalendarPage(Page("カレンダー"));
        About(Page("更新・情報"));
    }

    TabPage Page(string name)
    {
        TabPage p = new TabPage(name) { UseVisualStyleBackColor = true };
        tabs.TabPages.Add(p);
        return p;
    }

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); TopMost = cfg.TopMost; }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); TopMost = false; }

    public void Tab(int i)
    {
        tabs.SelectedIndex = i;
        filling = true;
        if (cfg.Size >= size.Minimum) size.Value = Math.Min(size.Maximum, cfg.Size);
        filling = false;
        clear.Value = 100 - cfg.Opacity; // 右クリックで変えた値に合わせる
        SizeText();
    }

    void SizeText() { sizeText.Text = cfg.Size / 2 + " %"; }

    void Designs(TabPage p)
    {
        Panel list = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        p.Controls.Add(list);
        View v = Sample();
        int y = 8;
        foreach (bool analog in new[] { true, false })
        {
            UI.Label(list, analog ? "アナログ(15種類と写真)" : "デジタル(15種類と写真)", 10, y, 300);
            y += 28;
            int h = analog ? 130 : 92;
            for (int i = 0; i < 16; i++)
            {
                bool a = analog;
                int k = i;
                Face f = Faces.Get(a, i);
                RadioButton b = new RadioButton
                {
                    Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Text = f.Name, TextImageRelation = TextImageRelation.ImageAboveText,
                    TextAlign = ContentAlignment.BottomCenter, ImageAlign = ContentAlignment.TopCenter, BackColor = Color.FromArgb(226, 231, 236), Font = new Font(Font.FontFamily, 8.5f),
                    Image = f.Render(v, UI.S(analog ? 94 : 112) / f.Unit.Width), Checked = cfg.Analog == a && (a ? cfg.AnalogFace : cfg.DigitalFace) == i
                };
                b.FlatAppearance.BorderColor = Color.FromArgb(200, 206, 212);
                b.FlatAppearance.CheckedBackColor = Color.FromArgb(120, 175, 240);
                UI.At(list, b, 10 + i % 5 * 123, y + i / 5 * (h + 6), 118, h);
                b.CheckedChanged += delegate { if (!b.Checked) return; g.Pick(a, k); g.Apply(); if (f.IsPhoto && !Photo.Has) EditPhoto(); };
                if (f.IsPhoto)
                {
                    photos.Add(b);
                    UI.Button(list, "写真を選ぶ・調整...", 133, y + 3 * (h + 6) + (h - 32) / 2, 180, EditPhoto);
                }
            }
            y += 4 * (h + 6) + 8;
        }
    }

    readonly List<RadioButton> photos = new List<RadioButton>(); // 「写真」の見本(アナログ、デジタルの順)

    void EditPhoto()
    {
        g.EditPhoto(this);
        View v = Sample();
        for (int i = 0; i < photos.Count; i++)
        {
            Face f = Faces.Get(i == 0, 15);
            Image old = photos[i].Image;
            photos[i].Image = f.Render(v, UI.S(i == 0 ? 94 : 112) / f.Unit.Width);
            old.Dispose();
        }
    }

    static View Sample()
    {
        View v = new View { Now = DateTime.Today.AddHours(10).AddMinutes(8).AddSeconds(36), Main = "10:08", Sec = "36", Seconds = true };
        v.Caption = v.Now.Month + "月" + v.Now.Day + "日";
        return v;
    }

    CheckBox Check(Control p, string text, int x, int y, bool on, Action<bool> set)
    {
        CheckBox c = UI.At(p, new CheckBox { Text = text, Checked = on }, x, y, 400, 28);
        c.CheckedChanged += delegate { set(c.Checked); g.Apply(); };
        return c;
    }

    void Look(TabPage p)
    {
        UI.Label(p, "大きさ", 20, 20, 90);
        size = UI.At(p, new TrackBar { Minimum = Config.MinSize, Maximum = Config.MaxSize, TickFrequency = 90, SmallChange = 10, LargeChange = 50, Value = cfg.Size }, 110, 16, 400, 45);
        sizeText = UI.Label(p, "", 520, 20, 100);
        size.ValueChanged += delegate { if (filling) return; g.Resize2(size.Value); SizeText(); };
        UI.Label(p, "透明度", 20, 70, 90);
        TrackBar o = UI.At(p, new TrackBar { Minimum = 0, Maximum = 100 - Config.MinOpacity, TickFrequency = 10, Value = 100 - cfg.Opacity }, 110, 66, 400, 45);
        clear = o;
        Label ot = UI.Label(p, 100 - cfg.Opacity + " %", 520, 70, 100);
        o.ValueChanged += delegate { cfg.Opacity = 100 - o.Value; ot.Text = o.Value + " %"; g.Apply(); };
        int y = 124;
        Check(p, "常に手前に表示", 20, y, cfg.TopMost, b => cfg.TopMost = b);
        Check(p, "位置と大きさを固定する", 20, y += 32, cfg.Locked, b => cfg.Locked = b);
        Check(p, "秒を表示", 20, y += 32, cfg.Seconds, b => cfg.Seconds = b);
        Check(p, "24時間表示(デジタル)", 20, y += 32, cfg.Hour24, b => cfg.Hour24 = b);
        Check(p, "日付を表示", 20, y += 32, cfg.Date, b => cfg.Date = b);
        Check(p, Linux.On ? "PCの起動時に自動で開く" : "Windowsの起動時に自動で開く", 20, y += 32, Startup.On, b => Startup.On = b);
        UI.Label(p, "時計の左下の角を引く、または Ctrl キーを押しながらマウスのホイールを回しても、大きさを変えられます。右上の角の位置は変わりません。\r\n時計をダブルクリックすると、アナログとデジタルが入れ替わります。", 20, y + 44, 610, 70);
    }

    void AlarmPage(TabPage p)
    {
        alarms = UI.At(p, new ListView { View = System.Windows.Forms.View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable }, 16, 16, 616, 330);
        alarms.Columns.Add("時刻", UI.S(100));
        alarms.Columns.Add("くり返し", UI.S(150));
        alarms.Columns.Add("名前", UI.S(210));
        alarms.Columns.Add("音", UI.S(120));
        alarms.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
        {
            if (filling) return;
            AlarmItem a = (AlarmItem)e.Item.Tag;
            a.Enabled = e.Item.Checked;
            if (a.Enabled && a.Days == 0) a.At = AlarmItem.NextTime(a.Hour, a.Minute, DateTime.Now);
            g.Apply();
        };
        alarms.DoubleClick += delegate { EditAlarm(); };
        UI.Button(p, "追加", 16, 356, 100, delegate
        {
            using (AlarmForm f = new AlarmForm(new AlarmItem(), cfg))
                if (f.ShowDialog(this) == DialogResult.OK) { cfg.Alarms.Add(f.Result); g.Apply(); FillAlarms(); }
        });
        UI.Button(p, "編集", 124, 356, 100, EditAlarm);
        UI.Button(p, "削除", 232, 356, 100, delegate { if (alarms.SelectedItems.Count > 0) { cfg.Alarms.Remove((AlarmItem)alarms.SelectedItems[0].Tag); g.Apply(); FillAlarms(); } });
        UI.Label(p, "音量", 16, 408, 60);
        TrackBar v = UI.At(p, new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Value = cfg.Volume }, 76, 404, 300, 45);
        v.ValueChanged += delegate { cfg.Volume = v.Value; g.Apply(); };
        UI.Button(p, "音を確かめる", 390, 404, 130, delegate { Sound.Test(alarms.SelectedItems.Count > 0 ? ((AlarmItem)alarms.SelectedItems[0].Tag).Sound : 0, cfg.Volume); });
        UI.Label(p, "PCの電源が切れているとき、スリープ中、このアプリを終了しているときは鳴りません。", 16, 460, 610);
        FillAlarms();
    }

    public void FillAlarms()
    {
        filling = true;
        alarms.Items.Clear();
        foreach (AlarmItem a in cfg.Alarms.OrderBy(a => a.Hour * 60 + a.Minute))
            alarms.Items.Add(new ListViewItem(new[] { a.Hour + ":" + a.Minute.ToString("00"), a.DaysText, a.Label, Sound.Names[Math.Max(0, Math.Min(Sound.Names.Length - 1, a.Sound))] }) { Checked = a.Enabled, Tag = a });
        filling = false;
    }

    void EditAlarm()
    {
        if (alarms.SelectedItems.Count == 0) return;
        AlarmItem old = (AlarmItem)alarms.SelectedItems[0].Tag;
        using (AlarmForm f = new AlarmForm(old, cfg))
        {
            if (f.ShowDialog(this) != DialogResult.OK) return;
            int i = cfg.Alarms.IndexOf(old);
            if (i < 0) cfg.Alarms.Add(f.Result); else cfg.Alarms[i] = f.Result;
            g.Apply();
            FillAlarms();
        }
    }

    void CalendarPage(TabPage p)
    {
        UI.Label(p, "取り込むカレンダー", 16, 10, 300);
        feeds = UI.At(p, new ListBox { IntegralHeight = false }, 16, 36, 470, 92);
        if (Google.Available) google = UI.Button(p, "", 496, 30, 134, GoogleButton);
        UI.Button(p, "URLで追加...", 496, Google.Available ? 65 : 36, 134, delegate
        {
            using (FeedForm f = new FeedForm())
                if (f.ShowDialog(this) == DialogResult.OK) { cfg.Feeds.Add(f.Result); CalendarsChanged(); }
        });
        UI.Button(p, "削除", 496, Google.Available ? 100 : 76, 134, delegate
        {
            int i = feeds.SelectedIndex, n0 = cfg.Google == null ? 0 : cfg.Google.Calendars.Count;
            if (i < 0) return;
            if (i < n0) cfg.Google.Calendars.RemoveAt(i); else cfg.Feeds.RemoveAt(i - n0);
            CalendarsChanged();
        });
        UI.Label(p, "時計の下に出す予定の数", 16, 142, 180);
        NumericUpDown n = UI.At(p, new NumericUpDown { Minimum = 0, Maximum = 8, Value = cfg.CalendarLines }, 200, 142, 60, 28);
        n.ValueChanged += delegate { cfg.CalendarLines = (int)n.Value; g.Apply(); };
        UI.Label(p, "予定のお知らせ", 300, 142, 110);
        int[] min = { -1, 0, 5, 10, 15, 30, 60 };
        ComboBox c = UI.At(p, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 414, 142, 130, 28);
        c.Items.AddRange(min.Select(m => m < 0 ? "知らせない" : m == 0 ? "開始時刻" : m + "分前").ToArray());
        c.SelectedIndex = Math.Max(0, Array.IndexOf(min, cfg.CalendarNotify));
        c.SelectedIndexChanged += delegate { cfg.CalendarNotify = min[c.SelectedIndex]; g.Apply(); };
        UI.Label(p, "これからの予定(10分ごとに読み直します)", 16, 182, 330);
        UI.Button(p, "今すぐ読み直す", 496, 178, 134, delegate { if (cfg.HasCalendar) { status.Text = "読み込み中..."; g.ReadCalendar(true); } });
        status = UI.At(p, new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window }, 16, 214, 614, 134);
        if (Google.Available)
        {
            UI.Label(p, "Googleカレンダーの追加のしかた\r\n1. 「Googleでログイン」を押すと、ブラウザーが開きます。アカウントを選び、カレンダーを見る許可をします。\r\n2. 時計に戻り、出したいカレンダーにチェックを入れます。他の人から共有されたものも選べます。\r\nアプリは予定を読むだけで、変更はしません。ログインの情報は暗号化してこのPCだけに保存します。", 16, 358, 614, 116);
            logout = UI.Button(p, "Googleからログアウト", 16, 478, 200, GoogleLogout);
        }
        FillFeeds();
        ShowCalendarStatus();
    }

    Button google, logout;

    void CalendarsChanged() { FillFeeds(); g.FeedsChanged(); ShowCalendarStatus(); }

    void GoogleButton()
    {
        GoogleAccount a = cfg.Google;
        string token;
        if (a == null)
        {
            Google.Login login = new Google.Login();
            token = null;
            if (!WaitForm.Run(this, "ブラウザーでGoogleにログインしてください。\r\n終わると、この画面は自動で閉じます。", delegate { token = login.Run(); }, login.Cancel) || token == null) return;
            a = new GoogleAccount { Secret = Feed.Lock(token) };
        }
        else token = Feed.Open(a.Secret);
        List<GoogleCalendar> all = null;
        string name = "";
        if (!WaitForm.Run(this, "カレンダーの一覧を読み込んでいます...", delegate { all = Google.Calendars(token, out name); }, null))
        {
            // 鍵が無効になっていたら、次に押したときにログインからやり直せるようにする
            if (cfg.Google != null && MessageBox.Show(this, "もう一度ログインしますか。", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) { cfg.Google = null; CalendarsChanged(); GoogleButton(); }
            return;
        }
        a.Name = name;
        using (PickForm f = new PickForm(all, a))
        {
            if (f.ShowDialog(this) == DialogResult.OK) a.Calendars = f.Result;
            else if (cfg.Google != null) return;
        }
        cfg.Google = a;
        CalendarsChanged();
    }

    void GoogleLogout()
    {
        if (cfg.Google == null || MessageBox.Show(this, "Googleからログアウトし、取り込んだカレンダーを外しますか。", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        string token = Feed.Open(cfg.Google.Secret);
        cfg.Google = null;
        CalendarsChanged();
        // Google側の許可も取り消す。失敗しても、このPCからは消えている
        System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { Google.Logout(token); } catch (Exception) { } });
    }

    void FillFeeds()
    {
        feeds.Items.Clear();
        if (cfg.Google != null) foreach (GoogleCalendar c in cfg.Google.Calendars) feeds.Items.Add("Google: " + c.Name);
        if (google != null) { google.Text = cfg.Google == null ? "Googleでログイン" : "カレンダーを選ぶ"; logout.Enabled = cfg.Google != null; }
        foreach (Feed f in cfg.Feeds) feeds.Items.Add(f.Name);
    }

    public void ShowCalendarStatus()
    {
        DateTime now = DateTime.Now, read = g.CalendarRead;
        List<string> l = new List<string>();
        if (g.CalendarStatus.Length > 0) l.Add(g.CalendarStatus);
        if (!cfg.HasCalendar) l.Add("まだカレンダーを追加していません。");
        else if (read == DateTime.MinValue && g.CalendarStatus.Length == 0) l.Add("読み込み中...");
        else if (read != DateTime.MinValue)
        {
            l.Add("最後に読み込んだ時刻: " + read.ToString("M/d H:mm"));
            List<CalEvent> e = g.Schedule.Where(x => x.End > now || x.Start >= now).ToList();
            l.AddRange(e.Select(x => g.When(x, now) + "  " + x.Title));
            if (e.Count == 0) l.Add("7日以内の予定はありません。");
        }
        status.Text = string.Join("\r\n", l);
    }

    void About(TabPage p)
    {
        UI.At(p, new PictureBox { Image = Faces.Analog[0].Render(new View { Now = DateTime.Today.AddHours(10).AddMinutes(8).AddSeconds(36) }, UI.S(130) / 200f), SizeMode = PictureBoxSizeMode.CenterImage }, 20, 20, 140, 140);
        Label t = UI.Label(p, "時計ガジェット", 180, 28, 400, 34);
        t.Font = new Font(Font.FontFamily, 16);
        UI.Label(p, "バージョン " + Updater.Current, 180, 70, 400);
        UI.Label(p, "発行: 医療法人慈善会", 180, 96, 400);
        UI.Label(p, "© 2026 医療法人慈善会  (MIT License)", 180, 122, 400);
        CheckBox a = Check(p, "新しい版が出たら自動で更新する", 20, 184, cfg.AutoUpdate, b => cfg.AutoUpdate = b);
        a.Width = UI.S(500);
        UI.Label(p, "6時間ごとに確認します。タイマーや計測の途中、アラームの直前には更新しません。更新すると時計が一度閉じ、自動で開き直します。設定は残ります。", 20, 216, 610, 50);
        UI.Button(p, "今すぐ更新を確認", 20, 276, 180, delegate { g.CheckUpdate(true); });
        UI.Button(p, "取扱説明書", 210, 276, 130, g.OpenManual);
        UI.Button(p, "配布ページ", 350, 276, 130, delegate { Gadget.Browse(Gadget.HomePage + "/releases"); });
    }
}

public class TimerForm : Form
{
    readonly NumericUpDown h, m, s;
    readonly ComboBox sound;
    public bool StartNow;
    public int Seconds { get { return (int)(h.Value * 3600 + m.Value * 60 + s.Value); } }
    public int SoundKind { get { return sound.SelectedIndex; } }

    public TimerForm(Config c)
    {
        UI.Setup(this, "タイマーの時間", 400, 236);
        TopMost = true;
        h = Num(24, 99, c.TimerSeconds / 3600, "時間");
        m = Num(148, 59, c.TimerSeconds / 60 % 60, "分");
        s = Num(262, 59, c.TimerSeconds % 60, "秒");
        int[] preset = { 1, 3, 5, 10, 15, 30 };
        for (int i = 0; i < preset.Length; i++) { int k = preset[i]; UI.Button(this, k + "分", 24 + i * 59, 72, 55, delegate { h.Value = 0; m.Value = k; s.Value = 0; }); }
        UI.Label(this, "音", 24, 126, 40);
        sound = UI.Sounds(this, 64, 126, c.TimerSound);
        UI.Button(this, "音を確かめる", 206, 122, 120, delegate { Sound.Test(sound.SelectedIndex, c.Volume); });
        AcceptButton = UI.Button(this, "開始", 88, 184, 92, delegate { StartNow = true; Done(); });
        UI.Button(this, "設定だけ", 188, 184, 92, Done);
        Button x = UI.Button(this, "キャンセル", 288, 184, 92, delegate { });
        x.DialogResult = DialogResult.Cancel;
        CancelButton = x;
    }

    NumericUpDown Num(int x, int max, int value, string unit)
    {
        NumericUpDown n = UI.At(this, new NumericUpDown { Maximum = max, Value = Math.Min(max, value), TextAlign = UI.Right }, x, 24, 62, 30);
        UI.Label(this, unit, x + 66, 24, 40);
        return n;
    }

    void Done()
    {
        if (Seconds == 0) { MessageBox.Show(this, "1秒以上の時間を入れてください。", Text); return; }
        DialogResult = DialogResult.OK;
    }
}

public class AlarmForm : Form
{
    public AlarmItem Result;

    public AlarmForm(AlarmItem a, Config c)
    {
        UI.Setup(this, "アラーム", 440, 280);
        StartPosition = FormStartPosition.CenterParent;
        UI.Label(this, "時刻", 20, 20, 70);
        NumericUpDown h = UI.At(this, new NumericUpDown { Maximum = 23, Value = a.Hour, TextAlign = UI.Right }, 96, 20, 60, 30);
        UI.Label(this, "時", 160, 20, 24);
        NumericUpDown m = UI.At(this, new NumericUpDown { Maximum = 59, Value = a.Minute, TextAlign = UI.Right }, 190, 20, 60, 30);
        UI.Label(this, "分(24時間表示)", 254, 20, 150);
        UI.Label(this, "名前", 20, 62, 70);
        TextBox name = UI.At(this, new TextBox { Text = a.Label, MaxLength = 60 }, 96, 62, 316, 30);
        UI.Label(this, "くり返し", 20, 104, 74);
        CheckBox[] d = new CheckBox[7];
        for (int i = 0; i < 7; i++)
        {
            int w = (i + 1) % 7; // 月曜から並べる
            d[w] = UI.At(this, new CheckBox { Text = "日月火水木金土"[w].ToString(), Checked = (a.Days >> w & 1) == 1 }, 96 + i * 46, 104, 46, 26);
        }
        UI.Label(this, "曜日を選ばないと、次にその時刻になったとき1回だけ鳴ります。", 20, 134, 410);
        UI.Label(this, "音", 20, 172, 70);
        ComboBox s = UI.Sounds(this, 96, 172, a.Sound);
        UI.Button(this, "音を確かめる", 238, 168, 120, delegate { Sound.Test(s.SelectedIndex, c.Volume); });
        AcceptButton = UI.Button(this, "保存", 220, 228, 94, delegate
        {
            Result = new AlarmItem { Hour = (int)h.Value, Minute = (int)m.Value, Label = name.Text.Trim(), Sound = s.SelectedIndex, Days = Enumerable.Range(0, 7).Sum(i => d[i].Checked ? 1 << i : 0) };
            Result.At = AlarmItem.NextTime(Result.Hour, Result.Minute, DateTime.Now);
            DialogResult = DialogResult.OK;
        });
        Button x = UI.Button(this, "キャンセル", 322, 228, 94, delegate { });
        x.DialogResult = DialogResult.Cancel;
        CancelButton = x;
    }
}

// 時間のかかる処理が終わるまで待つ画面
public class WaitForm : Form
{
    public static bool Run(Form owner, string text, Action work, Action cancel)
    {
        Exception error = null;
        bool done = false;
        using (WaitForm f = new WaitForm())
        {
            UI.Setup(f, "Googleカレンダー", 400, cancel == null ? 90 : 140);
            f.StartPosition = FormStartPosition.CenterParent;
            f.ControlBox = false;
            UI.Label(f, text, 20, 20, 360, 56);
            if (cancel != null) UI.Button(f, "キャンセル", 286, 94, 94, delegate { cancel(); f.Close(); });
            f.Shown += delegate
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try { work(); } catch (Exception e) { error = e; }
                    try { f.BeginInvoke((Action)delegate { done = true; f.Close(); }); }
                    catch (InvalidOperationException) { } // 取り消して閉じたあと
                });
            };
            f.ShowDialog(owner);
        }
        if (!done) return false;
        if (error != null) MessageBox.Show(owner, error.Message, "Googleカレンダー");
        else owner.Activate();
        return error == null;
    }
}

// 取り込むカレンダーを選ぶ
public class PickForm : Form
{
    public List<GoogleCalendar> Result;

    public PickForm(List<GoogleCalendar> all, GoogleAccount a)
    {
        UI.Setup(this, "カレンダーを選ぶ", 420, 380);
        StartPosition = FormStartPosition.CenterParent;
        UI.Label(this, a.Name, 20, 12, 380);
        UI.Label(this, "時計に出すカレンダーにチェックを入れてください。", 20, 36, 380);
        CheckedListBox l = UI.At(this, new CheckedListBox { CheckOnClick = true, IntegralHeight = false }, 20, 66, 380, 252);
        bool first = a.Calendars.Count == 0;
        for (int i = 0; i < all.Count; i++) l.Items.Add(all[i].Name, first ? all[i].Id == a.Name : a.Calendars.Any(c => c.Id == all[i].Id));
        AcceptButton = UI.Button(this, "決定", 204, 332, 94, delegate { Result = l.CheckedIndices.Cast<int>().Select(i => all[i]).ToList(); DialogResult = DialogResult.OK; });
        Button x = UI.Button(this, "キャンセル", 306, 332, 94, delegate { });
        x.DialogResult = DialogResult.Cancel;
        CancelButton = x;
    }
}

public class FeedForm : Form
{
    public Feed Result;

    public FeedForm()
    {
        UI.Setup(this, "URLでカレンダーを追加", 520, 300);
        StartPosition = FormStartPosition.CenterParent;
        UI.Label(this, "名前", 20, 20, 90);
        TextBox name = UI.At(this, new TextBox { Text = "Googleカレンダー", MaxLength = 40 }, 116, 20, 380, 30);
        UI.Label(this, "非公開URL", 20, 62, 90);
        TextBox url = UI.At(this, new TextBox(), 116, 62, 380, 30);
        UI.Label(this, "「iCal形式の非公開URL」(末尾が .ics)を貼り付けてください。暗号化してこのPCだけに保存します。\r\n場所: Googleカレンダーの設定で左の一覧からカレンダーを選び、「カレンダーの統合」の中にあります。\r\nこのURLを知っている人は誰でも予定を読めます。他の人に教えないでください。", 20, 98, 480, 134);
        Button ok = null;
        UI.Button(this, "Googleカレンダーの設定を開く", 20, 250, 230, delegate { Gadget.Browse("https://calendar.google.com/calendar/r/settings"); });
        ok = UI.Button(this, "追加", 300, 250, 94, delegate
        {
            string u;
            try { u = ICal.CheckUrl(url.Text); }
            catch (Exception e) { MessageBox.Show(this, e.Message, Text); return; }
            Result = new Feed { Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : "カレンダー", Secret = Feed.Lock(u) };
            DialogResult = DialogResult.OK;
        });
        AcceptButton = ok;
        Button x = UI.Button(this, "キャンセル", 402, 250, 94, delegate { });
        x.DialogResult = DialogResult.Cancel;
        CancelButton = x;
    }
}

// アラームやタイマーの知らせ。入力中の画面から操作を奪わないように、手前に出すが選択はしない
public class AlertForm : Form
{
    public event Action Snoozed;

    public AlertForm(string head, string text, int index)
    {
        UI.Setup(this, "時計ガジェット", 420, 190);
        StartPosition = FormStartPosition.Manual;
        Rectangle w = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(w.Left + (w.Width - Width) / 2 + UI.S(24) * (index % 6), w.Top + (w.Height - Height) / 3 + UI.S(24) * (index % 6));
        BackColor = Color.White;
        Label h = UI.Label(this, head, 20, 14, 380, 34);
        h.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        Label t = UI.Label(this, text, 20, 56, 380, 66);
        t.Font = new Font(Font.FontFamily, 11.5f);
        t.AutoEllipsis = true;
        UI.Button(this, "止める", 180, 138, 104, Close);
        UI.Button(this, "5分後にまた", 292, 138, 108, delegate { if (Snoozed != null) Snoozed(); Close(); });
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 8; return p; } } // WS_EX_TOPMOST
}
