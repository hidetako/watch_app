// 設定・アラーム・音・更新
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("時計ガジェット")]
[assembly: AssemblyProduct("時計ガジェット")]
[assembly: AssemblyCompany("医療法人慈善会")]
[assembly: AssemblyCopyright("© 2026 医療法人慈善会")]
[assembly: AssemblyVersion("1.1.8.0")]
[assembly: AssemblyFileVersion("1.1.8.0")]

public class AlarmItem
{
    public int Hour = 7, Minute;
    public string Label = "";
    public bool Enabled = true;
    public int Days;            // 曜日のビット(日曜=1、月曜=2、...)。0 は1回だけ
    public DateTime At;         // 1回だけのときの日時
    public int Sound;

    public static DateTime NextTime(int hour, int minute, DateTime after)
    {
        DateTime t = after.Date.AddHours(hour).AddMinutes(minute);
        return t > after ? t : t.AddDays(1);
    }

    // after より後で次に鳴る日時
    public DateTime Next(DateTime after)
    {
        if (!Enabled) return DateTime.MaxValue;
        if (Days == 0) return At > after ? At : DateTime.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            DateTime t = after.Date.AddDays(i).AddHours(Hour).AddMinutes(Minute);
            if (t > after && (Days >> (int)t.DayOfWeek & 1) == 1) return t;
        }
        return DateTime.MaxValue;
    }

    public string DaysText
    {
        get
        {
            if (Days == 0) return "1回だけ";
            if (Days == 127) return "毎日";
            if (Days == 62) return "平日(月～金)";
            if (Days == 65) return "土日";
            return string.Concat(new[] { 1, 2, 3, 4, 5, 6, 0 }.Where(d => (Days >> d & 1) == 1).Select(d => "日月火水木金土"[d].ToString()));
        }
    }
}

public class Feed
{
    public string Name = "", Secret = "";   // Secret は暗号化したURL

    // 非公開URLを知っていれば誰でも予定を読めるため、このPCの同じ利用者にしか戻せない形で保存する
    public static string Lock(string url) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(url), null, DataProtectionScope.CurrentUser)); }
    public static string Open(string secret) { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser)); }
    public string Url() { return Open(Secret); }
}

public class Config
{
    public bool Analog = true;
    public int AnalogFace, DigitalFace;
    public int Size = 220;          // アナログの直径(画面の点の数)。デジタルは同じ倍率
    public int Opacity = 100;
    public int X = int.MinValue, Y;
    public bool TopMost = true, Locked, Seconds = true, Hour24 = true, Date = true;
    public int TimerSeconds = 300, TimerSound, Volume = 70;
    public List<AlarmItem> Alarms = new List<AlarmItem>();
    public List<Feed> Feeds = new List<Feed>();
    public GoogleAccount Google;    // ログインしていなければ null
    public bool HasCalendar { get { return Feeds.Count > 0 || Google != null && Google.Calendars.Count > 0; } }
    public int CalendarLines = 3, CalendarNotify = 10;  // CalendarNotify: 何分前に知らせるか。負なら知らせない
    public PhotoCrop PhotoAnalog = new PhotoCrop(), PhotoDigital = new PhotoCrop();
    public int PhotoDark = 30;      // 写真を暗くする割合(%)
    public bool AutoUpdate = true;
    public string TriedVersion = "";

    public const int MinSize = 90, MaxSize = 900, MinOpacity = 20;

    public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WatchApp");
    static string FileName { get { return Path.Combine(Folder, "config.xml"); } }

    public static Config Load()
    {
        foreach (string f in new[] { FileName, FileName + ".bak" })
        {
            if (!File.Exists(f)) continue;
            try
            {
                using (FileStream s = File.OpenRead(f))
                {
                    Config c = (Config)new XmlSerializer(typeof(Config)).Deserialize(s);
                    c.Size = Math.Max(MinSize, Math.Min(MaxSize, c.Size));
                    c.Opacity = Math.Max(MinOpacity, Math.Min(100, c.Opacity));
                    c.PhotoAnalog.Fix();
                    c.PhotoDigital.Fix();
                    c.PhotoDark = Math.Max(0, Math.Min(80, c.PhotoDark));
                    c.TimerSeconds = Math.Max(1, Math.Min(359999, c.TimerSeconds));
                    c.Volume = Math.Max(0, Math.Min(100, c.Volume));
                    c.CalendarLines = Math.Max(0, Math.Min(8, c.CalendarLines));
                    return c;
                }
            }
            catch (InvalidOperationException) { } // 壊れていたら控えを使う
        }
        return new Config();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string tmp = FileName + ".tmp";
        using (FileStream s = File.Create(tmp)) new XmlSerializer(typeof(Config)).Serialize(s, this);
        if (File.Exists(FileName)) File.Replace(tmp, FileName, FileName + ".bak");
        else File.Move(tmp, FileName);
    }
}

public static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool On
    {
        get { if (Linux.On) return Linux.Startup; using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue("WatchApp") != null; }
        set
        {
            if (Linux.On) { Linux.Startup = value; return; }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
                if (value) k.SetValue("WatchApp", "\"" + Assembly.GetExecutingAssembly().Location + "\"");
                else k.DeleteValue("WatchApp", false);
        }
    }
}

// アラーム音はその場で合成する(音のファイルを持たない)
public static class Sound
{
    public static readonly string[] Names = { "電子音", "ベル", "チャイム", "やさしい音", "学校のチャイム" };
    static SoundPlayer player;

    static double Tone(double t, double freq, double decay) { return t < 0 ? 0 : Math.Sin(2 * Math.PI * freq * t) * Math.Exp(-t * decay) * Math.Min(1, t * 400); }

    static double[] schoolNotes;

    // 学校の「キンコンカンコン」。もとは18世紀の英国の鐘の旋律(ウェストミンスターの鐘)
    static double[] School(int rate)
    {
        if (schoolNotes != null) return schoolNotes;
        const double C = 261.63, F = 349.23, G = 392, A = 440, beat = .68 / .8, rest = .75 / .8, ring = 3; // 0.8倍の速さ(高さはそのまま)
        double[] tune = { F, A, G, C, F, G, A, F, A, F, G, C, C, G, A, F };
        double[] v = new double[(int)(rate * (16 * beat + 3 * rest + ring + .6))];
        for (int k = 0; k < 16; k++)
        {
            int from = (int)(rate * (k * beat + k / 4 * rest));
            // 鐘は倍音が濁り、高い音ほど早く消える
            for (int i = 0; i < rate * ring && from + i < v.Length; i++)
            {
                double t = (double)i / rate, f = tune[k], end = Math.Min(1, (ring - t) / .2);
                v[from + i] += end * (.34 * Tone(t, f, 1.5) + .2 * Tone(t, f * 2, 2.1) + .1 * Tone(t, f * 3.01, 3.4) + .06 * Tone(t, f * 4.17, 5.5) + .05 * Tone(t, f * .5, 1.8));
            }
        }
        return schoolNotes = v;
    }

    public static byte[] Wave(int kind, int volume)
    {
        const int rate = 22050;
        double[] school = kind == 4 ? School(rate) : null;
        int n = school != null ? school.Length : rate * 2;
        MemoryStream m = new MemoryStream();
        BinaryWriter w = new BinaryWriter(m);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate, v = 0;
            if (kind == 1) { for (int k = 0; k < 2; k++) v += .5 * Tone(t - k, 830, 3) + .3 * Tone(t - k, 1245, 4) + .2 * Tone(t - k, 2210, 6); }
            else if (kind == 2) v = .8 * Tone(t, 659.3, 2.4) + .8 * Tone(t - .55, 523.3, 2.4);
            else if (kind == 3) { double[] f = { 523.3, 659.3, 784, 1046.5 }; for (int k = 0; k < 4; k++) v += .45 * Tone(t - k * .22, f[k], 2.2); }
            else { double p = t % 1; if (p < .44 && p % .11 < .06) v = .8 * Math.Sin(2 * Math.PI * 2000 * t); }
            if (school != null) v = school[i];
            else if (t > 1.95) v *= (2 - t) / .05; // 繰り返しの継ぎ目の雑音を防ぐ
            w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32000 * volume / 100 * volume / 100));
        }
        return m.ToArray();
    }

    static bool testing;

    // 試し聞き。画面を閉じたら StopTest で止める(鳴っているアラームは止めない)
    public static void Test(int kind, int volume) { Play(kind, volume, false); testing = true; }
    public static void StopTest() { if (testing) Stop(); }

    public static void Play(int kind, int volume, bool loop)
    {
        Stop();
        if (Linux.On) { Linux.Play(Wave(kind, volume), loop); return; }
        player = new SoundPlayer(new MemoryStream(Wave(kind, volume)));
        if (loop) player.PlayLooping(); else player.Play();
    }

    public static void Stop()
    {
        testing = false;
        if (Linux.On) Linux.StopSound();
        if (player == null) return;
        player.Stop();
        player.Dispose();
        player = null;
    }
}

// 一時停止できる時間の計測。PCの時計を直しても狂わない
public class Meter
{
    readonly Stopwatch w = new Stopwatch();
    public bool Running { get { return w.IsRunning; } }
    public TimeSpan Elapsed { get { return w.Elapsed; } }
    public void Toggle() { if (w.IsRunning) w.Stop(); else w.Start(); }
    public void Stop() { w.Stop(); }
    public void Reset() { w.Reset(); }
}

public class ReleaseInfo
{
    public Version Version;
    public string Url, Sha256;
}

// GitHub のリリースを確認し、インストーラーを取得する
public static class Updater
{
    // GitHubのAPIは接続元ごとに回数制限があるため、制限の対象外の配布ファイルを読む
    const string Repo = "https://github.com/hidetako/watch_app/releases/";
    static string Folder { get { return Path.Combine(Config.Folder, "update"); } }

    public static Version Current
    {
        get
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            return new Version(v.Major, v.Minor, v.Build);
        }
    }

    // latest.json: {"version":"1.2.3","sha256":"...","linux":"..."}  linux はLinux用パッケージのハッシュ値
    public static ReleaseInfo Parse(string json)
    {
        Dictionary<string, object> d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
        object hashValue;
        d.TryGetValue(Linux.On ? "linux" : "sha256", out hashValue);
        string version = (string)d["version"], hash = hashValue as string ?? "";
        if (!Regex.IsMatch(version, @"^[0-9]+\.[0-9]+\.[0-9]+\z") || !Regex.IsMatch(hash, @"^[0-9a-f]{64}\z")) throw new Exception("更新情報の形式が正しくありません。");
        return new ReleaseInfo { Version = new Version(version), Sha256 = hash, Url = Repo + "download/v" + version + (Linux.On ? "/watchapp_" + version + "_all.deb" : "/WatchApp-Setup-" + version + ".exe") };
    }

    static HttpWebResponse Get(string url)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
        q.UserAgent = "WatchApp/" + Current;
        q.Timeout = q.ReadWriteTimeout = 15000;
        return (HttpWebResponse)q.GetResponse();
    }

    public static ReleaseInfo Latest()
    {
        using (HttpWebResponse p = Get(Repo + "latest/download/latest.json"))
        using (StreamReader r = new StreamReader(p.GetResponseStream(), Encoding.UTF8))
            return Parse(r.ReadToEnd());
    }

    public static string Download(ReleaseInfo r)
    {
        Directory.CreateDirectory(Folder);
        string file = Path.Combine(Folder, Linux.On ? "watchapp.deb" : "WatchApp-Setup.exe");
        using (HttpWebResponse p = Get(r.Url))
        using (Stream i = p.GetResponseStream())
        using (FileStream o = File.Create(file))
            i.CopyTo(o);
        string hash;
        using (SHA256 h = SHA256.Create())
        using (FileStream f = File.OpenRead(file))
            hash = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        if (hash != r.Sha256)
        {
            File.Delete(file);
            throw new Exception("ダウンロードしたファイルが壊れています。");
        }
        return file;
    }

    public static Process Install(string file, bool quiet)
    {
        if (Linux.On) return Linux.Install(file);
        return Process.Start(new ProcessStartInfo(file, (quiet ? "/VERYSILENT" : "/SILENT") + " /SUPPRESSMSGBOXES /NORESTART /relaunch=1") { UseShellExecute = false });
    }

    public static void CleanUp()
    {
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
        catch (IOException) { } // 更新直後で使用中なら次回の起動時に消す
        catch (UnauthorizedAccessException) { }
    }
}
