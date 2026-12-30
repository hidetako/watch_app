// 自動テスト。 Tests.exe logic | gui <画像の保存先> | online | update
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public static class Tests
{
    static int failed;
    static void Is(object got, object want, string what)
    {
        bool ok = Equals(got, want);
        if (ok && what == null) return;
        if (!ok) failed++;
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what + (ok ? "" : "  got=" + got + " want=" + want));
    }
    static void Throws(Action a, string what)
    {
        try { a(); } catch (Exception) { Is(true, true, what); return; }
        Is("no error", "error", what);
    }

    [STAThread]
    public static int Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (Linux.On) Linux.Certificates();
        Config.Folder = Path.Combine(Path.GetTempPath(), "WatchAppTest" + Process.GetCurrentProcess().Id);
        if (a[0] == "logic") { Logic(); GoogleLogic(); }
        else if (a[0] == "gui") Gui(a[1]);
        else if (a[0] == "online") Online();
        else if (a[0] == "install") { Config.Folder = a[2]; Updater.Install(a[1], true); Is(File.Exists(Path.Combine(a[2], "app/WatchApp.exe")), true, "新しい版を置く"); }
        else if (a[0] == "update")
        {
            Config.Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WatchApp");
            ReleaseInfo r = Updater.Latest();
            Console.WriteLine("latest " + r.Version);
            using (Process p = Updater.Install(Updater.Download(r), true)) { if (!p.WaitForExit(120000)) failed++; else Is(p.ExitCode, 0, "setup"); }
        }
        Console.WriteLine(failed == 0 ? "ALL OK" : failed + " FAILED");
        return failed == 0 ? 0 : 1;
    }

    static DateTime D(string s) { return DateTime.ParseExact(s, "yyyy-MM-dd HH:mm", null); }

    static string Cal(string body, string from, string to)
    {
        string t = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VTIMEZONE\r\nTZID:Test/Plus9\r\nBEGIN:STANDARD\r\nTZOFFSETFROM:+0900\r\nTZOFFSETTO:+0900\r\nDTSTART:19700101T000000\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n" + body.Replace("\n", "\r\n") + "\r\nEND:VCALENDAR\r\n";
        return string.Join(" | ", ICal.Read(t, D(from), D(to)).Select(e => (e.AllDay ? e.Start.ToString("MM-dd") : e.Start.ToString("MM-dd HH:mm") + "-" + e.End.ToString("HH:mm")) + " " + e.Title));
    }
    static string Ev(string s) { return "BEGIN:VEVENT\n" + s + "\nEND:VEVENT"; }

    static void Logic()
    {
        // アラーム(2026-12-25 は金曜日)
        AlarmItem w = new AlarmItem { Hour = 7, Minute = 30, Days = 62 };
        Is(w.Next(D("2026-12-25 07:29")), D("2026-12-25 07:30"), "平日: 当日");
        Is(w.Next(D("2026-12-25 07:30")), D("2026-12-28 07:30"), "平日: 金曜の次は月曜");
        Is(new AlarmItem { Hour = 0, Days = 1 << 5 }.Next(D("2026-12-25 00:00")), D("2027-01-01 00:00"), "週1回: 翌週");
        Is(new AlarmItem { Hour = 7, Days = 127, Enabled = false }.Next(D("2026-12-25 00:00")), DateTime.MaxValue, "オフ");
        Is(AlarmItem.NextTime(6, 0, D("2026-12-25 07:00")), D("2026-12-26 06:00"), "1回だけ: 過ぎた時刻は翌日");
        Is(w.DaysText + new AlarmItem { Days = 10 }.DaysText, "平日(月～金)月水", "曜日の表示");
        Is(Gadget.Span(TimeSpan.FromSeconds(3725)) + " " + Gadget.Span(TimeSpan.FromSeconds(65)), "1:02:05 01:05", "時間の表示");

        // 予定
        Is(Cal(Ev("DTSTART:20261225T050000Z\nDTEND:20261225T060000Z\nSUMMARY:会議\\, 第1"), "2026-12-25 00:00", "2026-12-26 00:00"), "12-25 14:00-15:00 会議, 第1", "UTCの予定を日本時間に");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20261225T090000\nDURATION:PT90M\nSUMMARY:長い\n 名前"), "2026-12-25 00:00", "2026-12-26 00:00"), "12-25 09:00-10:30 長い名前", "地域つき、長さ、折り返し");
        Is(Cal(Ev("DTSTART;TZID=\"Test/Plus9\":20261225T090000\nSUMMARY:A"), "2026-12-25 00:00", "2026-12-26 00:00"), "12-25 09:00-09:00 A", "知らない地域名はファイルの時差");
        Is(Cal(Ev("DTSTART;VALUE=DATE:20261224\nDTEND;VALUE=DATE:20261227\nSUMMARY:連休"), "2026-12-26 00:00", "2026-12-27 00:00"), "12-24 連休", "終日: 続いている");
        Is(Cal(Ev("DTSTART;VALUE=DATE:20261224\nDTEND;VALUE=DATE:20261225\nSUMMARY:昨日"), "2026-12-25 00:00", "2026-12-26 00:00"), "", "終日: 前日は出さない");
        string weekly = "UID:x\nDTSTART;TZID=Asia/Tokyo:20260105T100000\nDTEND;TZID=Asia/Tokyo:20260105T110000\nSUMMARY:回診\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR";
        Is(Cal(Ev(weekly), "2026-12-25 00:00", "2027-01-01 00:00"), "12-25 10:00-11:00 回診 | 12-28 10:00-11:00 回診 | 12-30 10:00-11:00 回診", "毎週 月水金");
        Is(Cal(Ev(weekly + "\nEXDATE;TZID=Asia/Tokyo:20261228T100000") + "\n" + Ev("UID:x\nRECURRENCE-ID:20261230T010000Z\nDTSTART:20261230T060000Z\nDTEND:20261230T070000Z\nSUMMARY:回診(変更)"), "2026-12-25 00:00", "2027-01-01 00:00"),
            "12-25 10:00-11:00 回診 | 12-30 15:00-16:00 回診(変更)", "くり返しの一部を削除・変更");
        Is(Cal(Ev("UID:x\nDTSTART;TZID=Asia/Tokyo:20260105T100000\nSUMMARY:隔週\nRRULE:FREQ=WEEKLY;INTERVAL=2"), "2026-12-20 00:00", "2027-01-10 00:00"), "12-21 10:00-10:00 隔週 | 01-04 10:00-10:00 隔週", "隔週");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20260109T180000\nSUMMARY:第2金\nRRULE:FREQ=MONTHLY;BYDAY=2FR"), "2026-12-01 00:00", "2027-01-31 00:00"), "12-11 18:00-18:00 第2金 | 01-08 18:00-18:00 第2金", "毎月第2金曜");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20260130T180000\nSUMMARY:最終平日\nRRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1"), "2026-12-01 00:00", "2027-01-31 00:00"), "12-31 18:00-18:00 最終平日 | 01-29 18:00-18:00 最終平日", "毎月最後の平日");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20260131T090000\nSUMMARY:31日\nRRULE:FREQ=MONTHLY"), "2026-11-01 00:00", "2027-01-31 23:00"), "12-31 09:00-09:00 31日 | 01-31 09:00-09:00 31日", "31日がない月は飛ばす");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20260126T090000\nSUMMARY:最終月\nRRULE:FREQ=MONTHLY;BYDAY=-1MO"), "2026-12-01 00:00", "2027-01-01 00:00"), "12-28 09:00-09:00 最終月", "毎月最終月曜");
        Is(Cal(Ev("DTSTART;VALUE=DATE:19600101\nSUMMARY:元日\nRRULE:FREQ=YEARLY"), "2026-12-25 00:00", "2027-01-03 00:00"), "01-01 元日", "毎年");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20261223T090000\nSUMMARY:3回\nRRULE:FREQ=DAILY;COUNT=3"), "2026-12-24 00:00", "2027-01-03 00:00"), "12-24 09:00-09:00 3回 | 12-25 09:00-09:00 3回", "回数つき");
        Is(Cal(Ev("DTSTART;TZID=Asia/Tokyo:20261223T090000\nSUMMARY:期限\nRRULE:FREQ=DAILY;UNTIL=20261225T000000Z"), "2026-12-24 00:00", "2027-01-03 00:00"), "12-24 09:00-09:00 期限 | 12-25 09:00-09:00 期限", "期限つき");
        Is(Cal(Ev("DTSTART:20261225T050000Z\nSUMMARY:中止\nSTATUS:CANCELLED"), "2026-12-25 00:00", "2026-12-26 00:00"), "", "中止は出さない");
        Is(Cal(Ev("DTSTART:20261225T050000Z\nSUMMARY:本体\nBEGIN:VALARM\nSUMMARY:通知\nEND:VALARM"), "2026-12-25 00:00", "2026-12-26 00:00"), "12-25 14:00-14:00 本体", "通知設定は読まない");
        Is(Cal(Ev("DTSTART:こわれた\nSUMMARY:x") + "\n" + Ev("DTSTART:20261225T050000Z\nSUMMARY:読める"), "2026-12-25 00:00", "2026-12-26 00:00"), "12-25 14:00-14:00 読める", "壊れた予定だけ飛ばす");
        Throws(delegate { ICal.Read("<!doctype html>", DateTime.Now, DateTime.Now); }, "カレンダーでないデータ");
        Is(ICal.CheckUrl(" webcal://example.com/a.ics "), "https://example.com/a.ics", "webcal");
        Throws(delegate { ICal.CheckUrl("https://calendar.google.com/calendar/u/0/r"); }, "画面のURLは断る");
        Throws(delegate { ICal.CheckUrl("http://example.com/a.ics"); }, "http は断る");

        // 更新情報と設定
        string hash = new string('a', 64);
        Is(Updater.Parse("{\"version\":\"1.2.3\",\"sha256\":\"" + hash + "\",\"linux\":\"" + hash + "\"}").Url, "https://github.com/hidetako/watch_app/releases/download/v1.2.3/" + (Linux.On ? "watchapp_1.2.3_all.deb" : "WatchApp-Setup-1.2.3.exe"), "更新のURL");
        Throws(delegate { Updater.Parse("{\"version\":\"1.2.3/../x\",\"sha256\":\"" + hash + "\",\"linux\":\"" + hash + "\"}"); }, "不正な版");
        Config c = new Config();
        c.Alarms.Add(new AlarmItem { Label = "朝礼", Days = 62 });
        c.Feeds.Add(new Feed { Name = "仕事", Secret = Feed.Lock("https://example.com/secret.ics") });
        c.Save(); c.Size = 333; c.Save();
        Is(Config.Load().Size + Config.Load().Alarms[0].Label + Config.Load().Feeds[0].Url(), "333朝礼https://example.com/secret.ics", "設定の保存");
        string xml = Path.Combine(Config.Folder, "config.xml");
        Is(File.ReadAllText(xml).Contains("secret.ics"), false, "URLをそのまま書かない");
        File.WriteAllText(xml, "broken");
        Is(Config.Load().Alarms.Count, 1, "壊れたら控えから戻す");
        for (int i = 0; i < Sound.Names.Length; i++)
        {
            byte[] w1 = Sound.Wave(i, 100);
            double peak = 0; int clip = 0;
            for (int k = 44; k + 1 < w1.Length; k += 2) { int x = Math.Abs((int)BitConverter.ToInt16(w1, k)); peak = Math.Max(peak, x); if (x >= 31990) clip++; }
            Is(BitConverter.ToInt32(w1, 40) == w1.Length - 44 && peak > 9000 && clip < 20, true, "音 " + Sound.Names[i] + " " + (w1.Length - 44) / 44100.0 + "秒 最大" + peak);
        }
        Is(Draw.KanjiText("2026年12月25日 10月20日 1月9日"), "二〇二六年十二月二十五日 十月二十日 一月九日", "漢数字の日付");
        Is(string.Join(",", new[] { -50, 0, 19, 20, 400, 681, 900 }.Select(at => Gadget.Snap(at, 300, 0, 1000, 20))), "0,0,0,20,400,700,700", "端に吸い付く範囲");
        // 写真のデザイン
        {
            Config pc = Photo.Cfg = new Config { PhotoDark = 0 };
            string file = Path.Combine(Path.GetTempPath(), "watch-photo-test.jpg");
            Func<bool, Color> at = analog => { using (Bitmap b = Faces.Get(analog, 15).Render(new View { Now = D("2026-12-30 03:00"), Main = "", Caption = "", ShortDate = "" }, 1)) return b.GetPixel(analog ? 60 : 20, analog ? 100 : 100); };
            Is(Photo.Has, false, "写真: 最初はなし");
            using (Bitmap b = new Bitmap(3000, 1000))
            {
                using (Graphics q = Graphics.FromImage(b)) { q.Clear(Color.Red); q.FillRectangle(Brushes.Blue, 1500, 0, 1500, 1000); }
                b.Save(file, System.Drawing.Imaging.ImageFormat.Jpeg);
                DateTime saved = File.GetLastWriteTimeUtc(file); long length = new FileInfo(file).Length;
                Photo.Choose(file);
                Is(File.GetLastWriteTimeUtc(file) == saved && new FileInfo(file).Length == length, true, "写真: 元のファイルは変えない");
                // 横倒しで撮った写真(向きの記録は「時計回りに90度回して見る」)
                byte[] plain = File.ReadAllBytes(file), exif = { 0xff, 0xe1, 0, 34, 0x45, 0x78, 0x69, 0x66, 0, 0, 0x49, 0x49, 0x2a, 0, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0 };
                File.WriteAllBytes(file + ".turn.jpg", plain.Take(2).Concat(exif).Concat(plain.Skip(2)).ToArray());
            }
            File.Delete(file); // 元の写真がなくなっても使える
            pc.PhotoAnalog.X = 0; Color l = at(true); pc.PhotoAnalog.X = 1; Color r = at(true);
            Is(l.R > 200 && l.B < 60 && r.B > 200 && r.R < 60, true, "写真: 見せる部分を動かせる " + l + r);
            pc.PhotoDark = 60; Is(at(true).B < 130, true, "写真: 暗くできる"); pc.PhotoDark = 0;
            SizeF hide = Photo.Hidden(new SizeF(100, 100), new PhotoCrop { Zoom = 2 });
            Is(Math.Abs(hide.Width - 500) < 2 && Math.Abs(hide.Height - 100) < .1, true, "写真: 隠れている長さ");
            Photo.Choose(file + ".turn.jpg");
            Is(pc.PhotoAnalog.X, .5, "写真: 選び直すと位置を戻す");
            hide = Photo.Hidden(new SizeF(100, 100), new PhotoCrop());
            Is(hide.Width < 1 && hide.Height > 190, true, "写真: 撮った向きに合わせて縦にする " + hide);
            Is(Photo.Orientation(new byte[] { 0xff, 0xd8, 0xff, 0xe1, 0xff, 0xff, 0x45, 0x78, 0x69, 0x66, 0, 0, 0x4d, 0x4d, 0, 42, 0xff, 0xff, 0xff, 0xff }), 1, "写真: 壊れた向きの記録で止まらない");
            File.WriteAllText(file + ".heic", "x"); string told = "";
            try { Photo.Choose(file + ".heic"); } catch (Exception x) { told = x.Message; }
            Is(told.Contains("HEIC") && Photo.Has, true, "写真: 読めない形式は知らせて、前の写真を残す");
            if (!Linux.On) using (FileStream f = File.OpenRead(file + ".turn.jpg")) using (Image i = Photo.ByWindows(f)) Is(i.Width > 900, true, "写真: Windowsの部品で読む");
            PhotoCrop broken = new PhotoCrop { X = double.NaN, Y = 7, Zoom = 99 }; broken.Fix();
            Is(broken.X + " " + broken.Y + " " + broken.Zoom, "0 1 4", "写真: おかしな設定値を直す");
            Photo.Remove(); Is(Photo.Has || File.Exists(Path.Combine(Config.Folder, "photo.jpg")), false, "写真: 外す");
            foreach (string e in new[] { ".turn.jpg", ".heic" }) File.Delete(file + e);
            Photo.Cfg = new Config();
        }
        // カレンダーを読む間隔
        DateTime t0 = D("2026-12-28 17:58");
        CalSource cs = new CalSource { Name = "x" };
        Is(cs.Due(t0, false), true, "カレンダー: 最初は読む");
        cs.Done(t0, new List<CalEvent>(), null);
        Is(cs.Due(t0.AddMinutes(25), false) + " " + cs.Due(t0.AddMinutes(35), false) + " " + cs.Due(t0.AddMinutes(1), true), "False True True", "カレンダー: 約30分ごと。手動ならすぐ");
        DateTime t9 = t0; List<double> waits = new List<double>();
        for (int i = 0; i < 6; i++) { cs.Done(t9, null, new BusyException(null)); waits.Add((cs.Next - t9).TotalHours); t9 = cs.Next; }
        Is(waits[0] > .8 && waits[0] < 1.2 && waits[1] > 1.6 && waits[1] < 2.4 && waits[2] > 3.3 && waits[5] < 7, true, "カレンダー: 429のたびに待ち時間を延ばす");
        Is(cs.Events != null && cs.Error.Contains("自動で読み直します"), true, "カレンダー: 429でも前の予定を残す");
        Is(cs.Due(cs.Tried.AddMinutes(5), true) + " " + cs.Due(cs.Tried.AddMinutes(11), true), "False True", "カレンダー: 断られている間の手動は10分に1回まで");
        cs.Done(t9, new List<CalEvent>(), null); cs.Done(t9, null, new BusyException("18000"));
        Is((cs.Next - t9).TotalHours >= 5, true, "カレンダー: 相手が指定した時間は待つ");
        // 実際の通信で429を受ける
        int port; { System.Net.Sockets.TcpListener l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        using (System.Net.HttpListener web = new System.Net.HttpListener())
        {
            web.Prefixes.Add("http://localhost:" + port + "/"); web.Start();
            int hits = 0; bool refuse = false;
            new System.Threading.Thread(delegate()
            {
                try
                {
                    while (true)
                    {
                        System.Net.HttpListenerContext x = web.GetContext(); hits++;
                        byte[] b = Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n");
                        if (refuse) { x.Response.StatusCode = 429; x.Response.AddHeader("Retry-After", "7200"); } else x.Response.OutputStream.Write(b, 0, b.Length);
                        x.Response.Close();
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
            string url = "http://localhost:" + port + "/a.ics"; DateTime when;
            Is(ICal.Cached(url, out when) == null, true, "カレンダー: 控えなし");
            ICal.Fetch(url);
            Is(ICal.Cached(url, out when), "BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n", "カレンダー: 読めたら控えを残す");
            Is(File.ReadAllText(Directory.GetFiles(Path.Combine(Config.Folder, "calendar"))[0]).Contains("VCALENDAR"), false, "カレンダー: 控えは暗号化する");
            refuse = true; TimeSpan after = TimeSpan.Zero;
            try { ICal.Fetch(url); } catch (BusyException b) { after = b.After; }
            Is(after.TotalSeconds, 7200.0, "カレンダー: 429と待ち時間を読み取る");
            Is(ICal.Cached(url, out when) != null && hits == 2, true, "カレンダー: 断られても控えは残る");
            ICal.Keep(new string[0]);
            Is(ICal.Cached(url, out when) == null, true, "カレンダー: 外したカレンダーの控えは消す");
        }
        // 数字の動き
        Motion mo = new Motion();
        Func<string, string, View> show = (m, s) => new View { Main = m, Sec = s, Now = D("2026-12-25 14:08") };
        mo.Update(MotionKind.Flip, show("09:59", "59"), 10);
        Is(mo.Active, false, "パタパタ: 変わらなければ動かない");
        mo.Update(MotionKind.Flip, show("10:00", "00"), 11);
        Is(mo.Get("m1").Shown + "" + mo.Get("m1").Next + mo.Active, "90True", "パタパタ: 9の札から0の札へ1枚で落ちる");
        for (double t = 11; t < 11.7; t += .01) mo.Update(MotionKind.Flip, show("10:00", "00"), t);
        Is(mo.Get("m1").Shown + "" + mo.Get("m5").Shown + mo.Active, "01False", "パタパタ: 落ちきったら止まる");
        double most = 0; for (double p = 0; p < .66; p += .01) { Is(Motion.Angle(p) >= most, true, null); most = Motion.Angle(p); }
        Is(Math.Abs(Motion.Angle(1) - 180) < .001 && Motion.Angle(.9) < 180, true, "パタパタ: 加速して落ち、少し跳ねて止まる");
        View sw = show("00:03", "42"); sw.Mode = Mode.Stopwatch;
        mo.Update(MotionKind.Flip, sw, 12);
        Is(mo.Get("s2").Next, '1', "パタパタ: 切り替えのときは途中の札を順にめくる");
        for (double t = 12; t < 13.5; t += .01) mo.Update(MotionKind.Flip, sw, t);
        Is(mo.Get("s2").Shown + "" + mo.Get("s1").Shown + mo.Active, "42False", "パタパタ: 途中をめくって正しい数字で止まる");
        mo.Update(MotionKind.Nixie, show("14:08", ""), 20);
        mo.Update(MotionKind.Nixie, show("14:09", ""), 20.016);
        for (double t = 20.032; t < 20.09; t += .016) mo.Update(MotionKind.Nixie, show("14:09", ""), t);
        Is(mo.Get("m1").Glow[8] > .1 && mo.Get("m1").Glow[9] > .1, true, "ニキシー管: 切り替わる間は2つの数字が光る");
        for (double t = 20.1; t < 22; t += .016) mo.Update(MotionKind.Nixie, show("14:09", ""), t);
        Is(mo.Get("m1").Glow[8] + " " + mo.Get("m1").Glow[9], "0 1", "ニキシー管: 前の数字は消える");
        View hour = show("15:00", ""); hour.Now = D("2026-12-25 15:00");
        HashSet<char> lit = new HashSet<char>();
        for (double t = 30; t < 32; t += .03) { hour.Now = D("2026-12-25 15:00").AddSeconds(t - 30); mo.Update(MotionKind.Nixie, hour, t); lit.Add(mo.Get("m1").Target); }
        hour.Now = D("2026-12-25 15:00").AddSeconds(2); mo.Update(MotionKind.Nixie, hour, 32);
        Is(lit.Count + " " + mo.Get("m1").Target, "10 0", "ニキシー管: 正時に全部の数字を光らせ、時刻に戻る");
        int drawn = 0;
        foreach (AnalogFace f in Faces.Analog)
            foreach (double k in new[] { 0, 1e-9, 1e-6, 1e-4, .001, .01, .5, .9999, 1 })
                foreach (Mode m in new[] { Mode.Timer, Mode.Stopwatch })
                    using (f.Render(new View { Mode = m, Main = "00:00", Sec = "00", Progress = k, Now = DateTime.Now }, 1.1f)) drawn++;
        Is(drawn, 288, "進み具合がどの値でも描ける");
        Is(Faces.Analog.Length + "/" + Faces.Digital.Length, "16/16", "デザインの数");
        Is(Faces.Analog.Select(f => f.Name).Concat(Faces.Digital.Select(f => f.Name)).Distinct().Count(), 32, "デザイン名の重複なし");
    }

    // Googleの代わりをする小さなサーバーで、ログインから予定の読み取りまでを確かめる
    static readonly List<string> seen = new List<string>();
    static string revoked = "";
    static void Serve(HttpListenerContext c)
    {
        string body = new StreamReader(c.Request.InputStream).ReadToEnd(), path = c.Request.Url.AbsolutePath, q = c.Request.Url.Query, r = "{}";
        lock (seen) seen.Add(c.Request.RawUrl + " " + body);
        bool auth = c.Request.Headers["Authorization"] == "Bearer AT";
        if (path == "/token") { if (body.Contains("refresh_token=BAD")) { c.Response.StatusCode = 400; r = "{\"error\":\"invalid_grant\"}"; } else r = "{\"access_token\":\"AT\",\"expires_in\":3600,\"refresh_token\":\"RT\",\"scope\":\"" + scope + "\"}"; }
        else if (path == "/revoke") revoked = body;
        else if (!auth) c.Response.StatusCode = 401;
        else if (path.EndsWith("calendarList")) r = q.Contains("pageToken=P2") ? "{\"items\":[{\"id\":\"me@example.com\",\"summary\":\"自分\",\"primary\":true,\"accessRole\":\"owner\"}]}" : "{\"nextPageToken\":\"P2\",\"items\":[{\"id\":\"x#y@group.v.calendar.google.com\",\"summary\":\"元の名前\",\"summaryOverride\":\"共有の予定\",\"accessRole\":\"reader\"}]}";
        else if (path.Contains("gone")) { c.Response.StatusCode = 404; }
        else r = "{\"items\":[{\"summary\":\"会議\",\"location\":\"A室\",\"start\":{\"dateTime\":\"2026-12-25T05:00:00Z\"},\"end\":{\"dateTime\":\"2026-12-25T15:00:00+09:00\"}},{\"start\":{\"date\":\"2026-12-25\"},\"end\":{\"date\":\"2026-12-26\"}},{\"summary\":\"昨日\",\"start\":{\"date\":\"2026-12-24\"},\"end\":{\"date\":\"2026-12-25\"}},{\"summary\":\"欠席\",\"attendees\":[{\"self\":true,\"responseStatus\":\"declined\"}],\"start\":{\"date\":\"2026-12-25\"},\"end\":{\"date\":\"2026-12-26\"}}]}";
        byte[] b = Encoding.UTF8.GetBytes(r);
        c.Response.OutputStream.Write(b, 0, b.Length);
        c.Response.Close();
    }
    const string Readonly = "https://www.googleapis.com/auth/calendar.readonly";
    static string scope = Readonly;

    static HttpListener Fake()
    {
        HttpListener h = new HttpListener();
        h.Prefixes.Add("http://127.0.0.1:18765/");
        h.Start();
        new Thread(delegate() { try { while (true) Serve(h.GetContext()); } catch (Exception) { } }) { IsBackground = true }.Start();
        Google.TokenUrl = "http://127.0.0.1:18765/token"; Google.RevokeUrl = "http://127.0.0.1:18765/revoke"; Google.ApiUrl = "http://127.0.0.1:18765/";
        Google.ClientId = "ID"; Google.ClientSecret = "SEC";
        return h;
    }
    static string Get(string url) { try { using (WebClient w = new WebClient { Encoding = Encoding.UTF8 }) return w.DownloadString(url); } catch (WebException) { return "ERR"; } }

    // ブラウザーの代わり。まず無関係な接続と偽の応答を送り、そのあと正しい応答を返す
    static void Browser(string url, string answer)
    {
        Dictionary<string, string> q = url.Substring(url.IndexOf('?') + 1).Split('&').Select(x => x.Split('=')).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1]));
        challenge = q["code_challenge"];
        Is(q["scope"] + " " + q["redirect_uri"].StartsWith("http://127.0.0.1:"), Readonly + " True", "読み取りだけの許可を求める");
        new Thread(delegate()
        {
            string s = q["redirect_uri"] + "/";
            Is(Get(s + "favicon.ico") + Get(s + "?code=FAKE&state=wrong"), "ERRERR", "合言葉の違う応答は受け付けない");
            Get(s + "?" + answer + "&state=" + q["state"]);
        }) { IsBackground = true }.Start();
    }
    static string challenge;

    static void GoogleLogic()
    {
        using (HttpListener h = Fake())
        {
            Google.OpenBrowser = u => Browser(u, "code=4%2FCODE");
            string t = new Google.Login().Run();
            Is(t, "RT", "Googleのログイン");
            string post = seen.First(x => x.StartsWith("/token"));
            string verifier = post.Split('&').First(x => x.StartsWith("code_verifier=")).Substring(14);
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                Is(Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_'), challenge, "ログインの横取り対策(PKCE)");
            Is(post.Contains("code=4%2FCODE&"), true, "正しい応答だけを使う");
            string me;
            Is(string.Join(",", Google.Calendars(t, out me).Select(c => c.Name)) + " " + me, "自分,共有の予定 me@example.com", "共有を含む一覧(複数ページ)");
            List<CalEvent> e = Google.Events(t, "x#y@group.v.calendar.google.com", D("2026-12-25 00:00"), D("2026-12-26 00:00"));
            Is(string.Join(" | ", e.Select(x => x.Start.ToString("HH:mm") + "-" + x.End.ToString("HH:mm") + x.Title + x.Place + x.AllDay)), "14:00-15:00会議A室False | 00:00-00:00予定ありTrue", "予定の読み取り");
            Is(seen.Last().Contains("x%23y"), true, "記号を含むカレンダー");
            Throws(delegate { Google.Events(t, "gone", DateTime.Now, DateTime.Now); }, "共有が外れたカレンダー");
            try { Google.Events("BAD", "a", DateTime.Now, DateTime.Now); Is(1, 0, "鍵が無効"); } catch (Exception x) { Is(x.Message.Contains("もう一度ログイン"), true, "鍵が無効なら案内する"); }
            Google.Logout(t);
            Is(revoked, "token=RT", "ログアウトで許可を取り消す");
            Google.OpenBrowser = u => Browser(u, "error=access_denied");
            Throws(delegate { new Google.Login().Run(); }, "許可しなかったとき");
            scope = "openid";
            Google.OpenBrowser = u => Browser(u, "code=A");
            Throws(delegate { new Google.Login().Run(); }, "カレンダーの許可が外されたとき");
            scope = Readonly;
            Google.Login l = new Google.Login();
            Google.OpenBrowser = delegate { new Thread(delegate() { Thread.Sleep(300); l.Cancel(); }) { IsBackground = true }.Start(); };
            Is(l.Run(), null, "途中で取り消し");
            Config c0 = new Config { Google = new GoogleAccount { Name = "me", Secret = Feed.Lock("RT"), Calendars = { new GoogleCalendar { Id = "a", Name = "あ" } } } };
            c0.Save();
            Is(Feed.Open(Config.Load().Google.Secret) + Config.Load().Google.Calendars[0].Name + File.ReadAllText(Path.Combine(Config.Folder, "config.xml")).Contains(">RT<"), "RTあFalse", "ログイン情報を暗号化して保存");
        }
    }

    static void Online()
    {
        string t = ICal.Download(ICal.CheckUrl("https://calendar.google.com/calendar/ical/ja.japanese%23holiday%40group.v.calendar.google.com/public/basic.ics"));
        List<CalEvent> e = ICal.Read(t, D("2027-01-01 00:00"), D("2027-01-02 00:00"));
        Console.WriteLine(string.Join(", ", e.Select(x => x.Title)));
        Is(e.Any(x => x.Title == "元日" && x.AllDay), true, "Googleの実際のカレンダー(日本の祝日)");
    }

    [DllImport("user32.dll")] static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);

    static void Pump(int ms) { Stopwatch s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } }
    static void Click(Point p) { Cursor.Position = p; Pump(250); mouse_event(2, 0, 0, 0, IntPtr.Zero); Pump(60); mouse_event(4, 0, 0, 0, IntPtr.Zero); Pump(350); }
    static void Drag(Point a, Point b)
    {
        Cursor.Position = a; Pump(250); mouse_event(2, 0, 0, 0, IntPtr.Zero); Pump(60);
        for (int i = 1; i <= 5; i++) { Cursor.Position = new Point(a.X + (b.X - a.X) * i / 5, a.Y + (b.Y - a.Y) * i / 5); Pump(40); }
        mouse_event(4, 0, 0, 0, IntPtr.Zero); Pump(300);
    }
    static string dir;
    static Bitmap Shot(string name, Rectangle r)
    {
        r.Intersect(Screen.PrimaryScreen.Bounds);
        Bitmap b = new Bitmap(r.Width, r.Height);
        using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
        b.Save(Path.Combine(dir, name + ".png"));
        return b;
    }
    // 針と重なっても判定が変わらないよう、4か所の平均で比べる
    static float Bright(Bitmap b)
    {
        int m = b.Width / 2, d = b.Width / 6;
        return new[] { new Point(m - d, m - d), new Point(m + d, m - d), new Point(m - d, m + d), new Point(m + d, m + d) }.Average(p => b.GetPixel(p.X, p.Y).GetBrightness());
    }
    static IEnumerable<Control> All(Control c) { return c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x))); }
    static Form Find<T>() where T : Form { return Application.OpenForms.OfType<T>().FirstOrDefault(); }

    static void Gui(string folder)
    {
        dir = folder;
        Directory.CreateDirectory(dir);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Thread main = Thread.CurrentThread;
        // 止まったら、画面と止まった場所を残して終わる
        new Thread(delegate()
        {
            Thread.Sleep(120000);
            Console.WriteLine("FAIL 時間切れ");
            Shot("timeout", Screen.PrimaryScreen.Bounds).Dispose();
#pragma warning disable 618
            main.Suspend();
            Console.WriteLine(new StackTrace(main, false));
#pragma warning restore 618
            Console.Out.Flush();
            Process.GetCurrentProcess().Kill();
        }) { IsBackground = true }.Start();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // 盤面の一覧(実際のWindowsの文字で確認する)
        foreach (bool an in new[] { true, false })
            for (int mode = 0; mode < 3; mode++)
            {
                int w = an ? 210 : 330, h = an ? 210 : 150;
                using (Bitmap b = new Bitmap(w * 5, h * 3))
                using (Graphics q = Graphics.FromImage(b))
                {
                    q.Clear(Color.FromArgb(110, 140, 150));
                    for (int i = 0; i < 15; i++)
                    {
                        View v = new View { Mode = (Mode)mode, Now = D("2026-12-25 14:08").AddSeconds(36), ShortDate = "12/25 金", Main = mode == 1 ? "1:04:32" : "14:08", Sec = mode == 1 ? "" : "36", Caption = mode == 0 ? "2026年12月25日(金)" : mode == 1 ? "タイマー" : "ストップウォッチ", Progress = .7 };
                        using (Bitmap f = Faces.Get(an, i).Render(v, 1)) q.DrawImageUnscaled(f, i % 5 * w + 5, i / 5 * h + 5);
                    }
                    b.Save(Path.Combine(dir, "faces-" + (an ? "analog-" : "digital-") + mode + ".png"));
                }
            }

        Press(dir);

        Config c = new Config { X = 300, Y = 120, AutoUpdate = false };
        Form backdrop = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = Screen.PrimaryScreen.Bounds, BackColor = Color.FromArgb(120, 160, 190), ShowInTaskbar = false };
        backdrop.Show();
        Cursor.Position = new Point(5, 5);
        Gadget g = new Gadget(c);
        g.Show();
        Pump(800);
        Point center = new Point(c.X + 110, c.Y + 110);
        using (Bitmap b = Shot("gadget", new Rectangle(c.X - 20, c.Y - 10, 320, 330)))
        {
            Is(b.GetPixel(21, 11).ToArgb(), backdrop.BackColor.ToArgb(), "盤面の外は透明");
            // 時刻によっては針が重なるので、離れた4か所のうち2か所以上で確かめる
            Is(new[] { new Point(40, 20), new Point(-40, 20), new Point(40, -20), new Point(-40, -20) }.Count(o => b.GetPixel(20 + 110 + o.X, 10 + 110 + o.Y).GetBrightness() > .85) >= 2, true, "盤面が見える");
        }
        Cursor.Position = center; Pump(400);
        Shot("gadget-hover", new Rectangle(c.X - 20, c.Y - 10, 320, 330)).Dispose();
        Click(g.Where("タイマー"));
        Is(g.Mode, Mode.Timer, "ボタンでタイマーに切り替え");
        c.TimerSeconds = 2;
        Click(g.Where("開始"));
        Is(g.Timer.Running, true, "タイマー開始");
        Shot("timer", new Rectangle(c.X - 20, c.Y - 10, 320, 330)).Dispose();
        Pump(2300);
        Form alert = Find<AlertForm>();
        Is(alert != null, true, "タイマー終了の知らせ");
        if (alert != null) { Shot("alert", alert.Bounds).Dispose(); alert.Close(); }
        Is(g.Timer.Running, false, "終わったら止まる");
        Cursor.Position = center; Pump(300);
        Click(g.Where("計測"));
        Click(g.Where("開始")); Pump(600);
        Click(g.Where("ラップ")); Pump(300);
        Click(g.Where("ラップ"));
        Click(g.Where("停止"));
        TimeSpan e1 = g.Watch.Elapsed;
        View sv = g.Current(DateTime.Now);
        Is(Math.Abs(sv.Spin - e1.TotalSeconds % 1) < .001, true, "1秒で回る針の位置");
        Is(g.Laps.Count + " " + g.Watch.Running, "2 False", "ストップウォッチとラップ");
        Is(g.Watch.Elapsed > TimeSpan.FromSeconds(1), true, "経過時間");
        Shot("stopwatch", new Rectangle(c.X - 20, c.Y - 10, 320, 330)).Dispose();
        Click(g.Where("リセット"));
        Is(g.Laps.Count, 0, "リセット");
        Click(g.Where("時計"));

        Drag(center, new Point(center.X + 100, center.Y + 40));
        Is(c.X + "," + c.Y, "400,160", "引いて動かす");
        center.Offset(100, 40);
        Cursor.Position = center; Pump(300);
        int old = c.Size;
        Point corner = new Point(c.X + 6, c.Y + 220 - 6);
        Drag(corner, new Point(corner.X - 60, corner.Y + 60));
        Is(c.Size - old, 60, "左下の角を引いて大きさを変える");
        Is(c.X + c.Size + "," + c.Y, "620,160", "大きさを変えても右上の角は動かない");
        g.Resize2(200);
        Is(c.X + c.Size + "," + c.Y, "620,160", "小さくしても右上の角は動かない");
        g.Pick(false, 0);
        Is(c.X + 320 + "," + c.Y, "620,160", "デジタルに替えても右上の角は動かない");
        g.Pick(true, 0); g.Resize2(280);
        // 端に吸い付く
        Pump(300);
        Point hold = new Point(c.X + 140, c.Y + 60), start0 = new Point(c.X, c.Y);
        Drag(hold, new Point(hold.X - start0.X + 15, hold.Y - start0.Y + 12));
        Is(c.X + "," + c.Y, "0,0", "左上の近くで離すと、左端と上端にそろう");
        hold = new Point(140, 60);
        Drag(hold, new Point(hold.X + 340, hold.Y + 160));
        Is(c.X + "," + c.Y, "340,160", "端から引き離せる");
        Pump(300);
        Is(Config.Load().Size, c.Size, "大きさを保存");
        Pump(300);
        Cursor.Position = new Point(5, 5); Pump(300);
        Rectangle half = new Rectangle(c.X, c.Y, c.Size, c.Size);
        float before0, after0;
        using (Bitmap b = Shot("opacity-0", half)) before0 = Bright(b);
        c.Opacity = 40; g.Apply(); Pump(300);
        using (Bitmap b = Shot("opacity-60", half)) after0 = Bright(b);
        Is(after0 < before0 - .05, true, "透明度を上げると背景が透ける");
        c.Opacity = 100; g.Apply();
        // 画面の下の端でもボタンを押せる
        c.Y = 5000; g.Open(); Pump(300);
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        Is(c.Y + c.Size, work.Bottom, "画面の外に出さない");
        Cursor.Position = new Point(c.X + c.Size / 2, c.Y + 60); Pump(400);
        Is(work.Contains(g.Where("設定")), true, "下の端でもボタンが画面内");
        // 四隅に置いた小さな時計で、ボタンがすべて画面内に出る。大きくしてもはみ出さない
        foreach (bool analog in new[] { true, false })
            foreach (Point corner0 in new[] { new Point(-900, -900), new Point(9000, -900), new Point(-900, 9000), new Point(9000, 9000) })
            {
                c.Analog = analog; c.Size = 100; c.X = corner0.X; c.Y = corner0.Y;
                g.Open(); Pump(150);
                SizeF unit = Faces.Get(analog, 0).Unit;
                Func<Rectangle> face = () => new Rectangle(c.X, c.Y, (int)(unit.Width * c.Size / 200), (int)(unit.Height * c.Size / 200));
                string name = (analog ? "アナログ " : "デジタル ") + (corner0.X < 0 ? "左" : "右") + (corner0.Y < 0 ? "上" : "下");
                Is(face().X == work.X || face().Right >= work.Right - 1, true, name + ": 盤面を端まで寄せられる");
                Cursor.Position = new Point(face().X + face().Width / 2, face().Y + face().Height / 2); Pump(350);
                Is(new[] { "時計", "タイマー", "計測", "アラーム", "設定" }.All(n => work.Contains(g.Area(n))), true, name + ": ボタンがすべて画面内");
                if (analog) { Rectangle z = new Rectangle(corner0.X < 0 ? 0 : work.Right - 320, corner0.Y < 0 ? 0 : work.Bottom - 260, 320, 260); Shot("corner-" + (corner0.X < 0 ? "L" : "R") + (corner0.Y < 0 ? "T" : "B"), z).Dispose(); }
                g.Resize2(400); Pump(100);
                Is(work.Contains(face()), true, name + ": 大きくしてもはみ出さない");
                g.Resize2(5000); Pump(100);
                Is(work.Contains(face()), true, name + ": 画面より大きくならない");
                Cursor.Position = new Point(work.Width / 2, work.Height / 2);
            }
        c.Analog = true; c.Size = 220; c.X = 5000; c.Y = 5000; g.Open(); Pump(300);
        Cursor.Position = new Point(c.X + 110, c.Y + 60); Pump(400);
        Click(g.Where("設定"));
        Form set = Find<SettingsForm>();
        Is(set != null, true, "設定が開く");
        Is(set.TopMost, true, "設定が時計に隠れない");
        // 設定を最小化したままでも、ボタンを押すと出てくる
        foreach (string name in new[] { "設定", "アラーム" })
        {
            set.WindowState = FormWindowState.Minimized; Pump(500);
            Cursor.Position = new Point(5, 5); Pump(300);
            Cursor.Position = new Point(c.X + c.Size / 2, c.Y + 60); Pump(400);
            Click(g.Where(name)); Pump(300);
            Is(set.WindowState + " " + set.Visible, "Normal True", "最小化した設定が「" + name + "」で戻る");
        }
        set.Hide(); Pump(200);
        // 透けたデジタル時計で、すべてのボタンを押す
        {
            int size0 = c.Size, x0 = c.X, y0 = c.Y; bool top0 = c.TopMost;
            c.Opacity = 53; c.TopMost = false; g.Pick(false, 4); g.Resize2(320); c.X = 300; c.Y = 0; g.Open(); g.Apply();
            Action over = delegate { Cursor.Position = new Point(5, 700); Pump(300); Cursor.Position = new Point(c.X + 200, c.Y + 60); Pump(400); };
            over(); Click(g.Where("計測")); Is(g.Mode, Mode.Stopwatch, "透けた時計: 計測");
            over(); Click(g.Where("開始")); Is(g.Watch.Running, true, "透けた時計: 開始");
            over(); Click(g.Where("停止")); Is(g.Watch.Running, false, "透けた時計: 停止");
            over(); Click(g.Where("リセット")); Is(g.Watch.Elapsed, TimeSpan.Zero, "透けた時計: リセット");
            over(); Click(g.Where("タイマー")); Is(g.Mode, Mode.Timer, "透けた時計: タイマー");
            over(); Click(g.Where("時計")); Is(g.Mode, Mode.Clock, "透けた時計: 時計");
            over(); Click(g.Where("設定")); Is(set.Visible, true, "透けた時計: 設定");
            set.Hide(); over(); Click(g.Where("アラーム")); Is(set.Visible, true, "透けた時計: アラーム");
            c.Opacity = 100; c.TopMost = top0; g.Pick(true, 0); g.Resize2(size0); c.X = x0; c.Y = y0; g.Open(); g.Apply(); Pump(300);
        }
        // 写真を選ぶ画面
        {
            string file = Path.Combine(dir, "photo-source.png");
            using (Bitmap b = new Bitmap(1600, 900))
            {
                using (Graphics q = Graphics.FromImage(b))
                using (System.Drawing.Drawing2D.LinearGradientBrush sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1600, 900), Color.FromArgb(60, 120, 200), Color.FromArgb(250, 200, 160), 90f))
                {
                    q.FillRectangle(sky, 0, 0, 1600, 900);
                    q.FillPolygon(Brushes.SlateGray, new[] { new Point(0, 900), new Point(500, 350), new Point(800, 650), new Point(1150, 250), new Point(1600, 900) });
                }
                b.Save(file);
            }
            c.Analog = true;
            using (PhotoForm f = new PhotoForm(g))
            {
                f.Show(set); f.TopMost = true; Pump(200);
                f.Pick(file); Pump(200);
                Is(c.AnalogFace + " " + Photo.Has, "15 True", "写真を選ぶと写真のデザインになる");
                double was = c.PhotoAnalog.X;
                Point mid = f.PointToScreen(new Point(f.ClientSize.Width / 2, f.ClientSize.Height / 3));
                Drag(mid, new Point(mid.X - 40, mid.Y));
                Is(c.PhotoAnalog.X > was + .05, true, "見本を引いて位置を変える");
                Shot("photo-form", f.Bounds).Dispose();
                f.Close();
            }
            Shot("photo-analog", new Rectangle(c.X - 10, c.Y - 10, c.Size + 20, c.Size + 20)).Dispose();
            g.Pick(false, 15); g.Apply(); Pump(300);
            Shot("photo-digital", new Rectangle(c.X - 10, c.Y - 10, 380, 180)).Dispose();
            File.Delete(file); Photo.Remove(); g.Pick(true, 0); g.Apply(); Pump(200);
        }

        // アラーム
        DateTime now = DateTime.Now;
        g.CheckAlarms(now);
        c.Alarms.Add(new AlarmItem { Hour = 7, Minute = 0, Days = 62, Label = "起床" });
        c.Alarms.Add(new AlarmItem { Label = "会議の準備", At = now.AddMinutes(1), Hour = now.AddMinutes(1).Hour, Minute = now.AddMinutes(1).Minute, Sound = 1 });
        c.Alarms.RemoveAll(x => x.Days != 0 && x.Next(now) < now.AddHours(1));
        g.CheckAlarms(now.AddSeconds(59)); Is(Find<AlertForm>() == null, true, "時刻の前は鳴らない");
        g.CheckAlarms(now.AddSeconds(61)); Is(Find<AlertForm>() != null, true, "時刻に鳴る");
        Is(c.Alarms.Last().Enabled, false, "1回だけのアラームは切れる");
        if (Find<AlertForm>() != null) Find<AlertForm>().Close();
        Is(Find<AlertForm>() == null, true, "止める");

        // Googleログインの画面操作
        HttpListener fake = Fake();
        set.Close();
        g.OpenSettings(3); Pump(400);
        set = Find<SettingsForm>();
        Google.OpenBrowser = delegate(string u) { Shot("google-wait", new Rectangle(0, 0, 1024, 768)).Dispose(); Browser(u, "code=A"); };
        System.Windows.Forms.Timer ok = new System.Windows.Forms.Timer { Interval = 300 };
        ok.Tick += delegate
        {
            PickForm f = (PickForm)Find<PickForm>();
            if (f == null) return;
            ok.Stop();
            CheckedListBox l = f.Controls.OfType<CheckedListBox>().First();
            Is(l.GetItemChecked(0) + "" + l.GetItemChecked(1), "TrueFalse", "最初は自分のカレンダーを選んでおく");
            l.SetItemChecked(1, true);
            Pump(200);
            Shot("google-pick", f.Bounds).Dispose();
            ((Button)f.AcceptButton).PerformClick();
        };
        ok.Start();
        All(set).OfType<Button>().First(b => b.Text == "Googleでログイン").PerformClick();
        Is(c.Google != null && c.Google.Calendars.Count == 2, true, "ログインして2つのカレンダーを選ぶ");
        for (int i = 0; i < 50 && g.CalendarRead == DateTime.MinValue; i++) Pump(100);
        Is(g.CalendarRead != DateTime.MinValue && g.CalendarStatus.Length == 0, true, "Googleの予定を読み込む");
        Shot("google-settings", set.Bounds).Dispose();
        c.Google = null; g.FeedsChanged();
        fake.Stop();

        // 予定
        c.Feeds.Add(new Feed { Name = "仕事(例)", Secret = Feed.Lock("https://example.invalid/a.ics") });
        c.CalendarNotify = -1;
        g.ReadCalendar();
        for (int i = 0; i < 100 && g.CalendarStatus.Length == 0; i++) Pump(200);
        Is(g.CalendarStatus.Contains("接続できません") && !g.CalendarStatus.Contains("example.invalid"), true, "つながらないときの表示にURLを出さない");
        DateTime day = DateTime.Today.AddDays(1);
        g.Schedule = new List<CalEvent> { new CalEvent { Title = "朝の会議(例)", Start = day.AddHours(8.5), End = day.AddHours(9), Place = "会議室" }, new CalEvent { Title = "外来(例)", Start = day.AddHours(9), End = day.AddHours(12) }, new CalEvent { Title = "院内研修(例)", Start = day.AddDays(1), End = day.AddDays(2), AllDay = true } };
        g.CalendarRead = DateTime.Now; g.CalendarStatus = "";
        c.X = 60; c.Y = 60; c.Size = 220;
        set.Hide();
        g.Open(); Pump(300);
        Shot("calendar", new Rectangle(c.X - 20, c.Y - 10, 320, 370)).Dispose();
        c.CalendarNotify = 10;
        g.CheckAlarms(day.AddHours(8.5).AddMinutes(-9));
        Is(Find<AlertForm>() != null, true, "予定の10分前に知らせる");
        if (Find<AlertForm>() != null) { Pump(200); Shot("alert-calendar", Find<AlertForm>().Bounds).Dispose(); Find<AlertForm>().Close(); }
        g.CheckAlarms(day.AddHours(8.5).AddMinutes(-8));
        Is(Find<AlertForm>() == null, true, "同じ予定は1回だけ知らせる");

        for (int d = 0; d < 15; d += 4) { g.Pick(false, d); g.Apply(); Cursor.Position = new Point(5, 5); Pump(300); Shot("digital-" + d, new Rectangle(c.X - 20, c.Y - 10, 420, 320)).Dispose(); }
        ((SettingsForm)set).FillAlarms();
        ((SettingsForm)set).ShowCalendarStatus();
        for (int i = 0; i < 5; i++) { g.OpenSettings(i); Pump(400); Shot("settings-" + i, set.Bounds).Dispose(); }
        foreach (Form f in new Form[] { new TimerForm(c), new AlarmForm(c.Alarms.Last(), c), new FeedForm() }) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(500, 100); f.Show(); f.Activate(); Pump(300); Shot(f.GetType().Name, f.Bounds).Dispose(); f.Close(); }

        // 動く数字を実際の画面で動かす
        set.Hide();
        Console.WriteLine("Windows animations: " + Gadget.WindowsAnimations);
        Motion.Force = true;
        foreach (int k in new[] { 3, 4 })
        {
            g.Pick(false, k); g.Apply(); Cursor.Position = new Point(5, 5);
            Pump(400);
            int second = DateTime.Now.Second;
            while (DateTime.Now.Second == second) Pump(5);
            for (int i = 0; i < 60 && !g.Moving; i++) Pump(5);
            Is(g.Moving, true, Faces.Digital[k].Name + "が画面で動く");
            Rectangle f = new Rectangle(c.X, c.Y, (int)(320 * c.Size / 200f), (int)(140 * c.Size / 200f));
            for (int i = 0; i < 4; i++) { Shot("motion-" + k + "-" + i, f).Dispose(); Pump(k == 3 ? 25 : 70); }
            if (k == 4)
            {
                // 1枚落ちる間のコマ数
                for (int i = 0; i < 300 && g.Moving; i++) Pump(5);
                for (int i = 0; i < 400 && !g.Moving; i++) Pump(5);
                int first = g.Frames; Stopwatch time = Stopwatch.StartNew();
                while (g.Moving && time.ElapsedMilliseconds < 2000) { Application.DoEvents(); Thread.Sleep(1); }
                Console.WriteLine("flip " + (g.Frames - first) + " frames in " + time.ElapsedMilliseconds + " ms");
                Is(g.Frames - first >= 14, true, "パタパタがなめらかに動く");
            }
            int still = 0;
            for (int i = 0; i < 40; i++) { Pump(20); if (!g.Moving) still++; }
            Is(still > 5, true, Faces.Digital[k].Name + "は変わり終えると止まる");
            Stopwatch one = Stopwatch.StartNew();
            for (int i = 0; i < 40; i++) g.Resize2(c.Size);
            Console.WriteLine("draw " + Faces.Digital[k].Name + " " + one.ElapsedMilliseconds / 40.0 + " ms");
        }

        // 描画の重さと、描画部品の解放もれ
        c.Analog = true;
        Process me = Process.GetCurrentProcess();
        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) { c.AnalogFace = i % 15; c.Size = 200 + i % 7 * 10; g.Resize2(c.Size); }
        Console.WriteLine("draw " + sw.ElapsedMilliseconds / 100.0 + " ms");
        int before = Gdi(me);
        for (int i = 0; i < 200; i++) { c.AnalogFace = i % 15; g.Resize2(200 + i % 7 * 10); }
        Is(Gdi(me) - before < 20, true, "描画部品がたまらない");
        g.Quit();
        Pump(200);
        Is(Config.Load().Alarms.Count > 0, true, "終了時に保存");
        backdrop.Close();
    }
    // 紹介ページ用の画像(1600×1000)と、背景の透けた時計
    static void Press(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, "press"));
        View v = new View { Now = D("2026-12-28 10:08").AddSeconds(36), Main = "10:08", Sec = "36", Seconds = true, Caption = "2026年12月28日(月)", ShortDate = "12/28 月" };
        Photo.Choose(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../tests/assets/scene.jpg"));
        Action<string, Color, Color, Action<Graphics>> page = delegate(string name, Color top, Color bottom, Action<Graphics> draw)
        {
            using (Bitmap b = new Bitmap(1600, 1000))
            {
                using (Graphics q = Graphics.FromImage(b))
                using (System.Drawing.Drawing2D.LinearGradientBrush f = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1600, 1000), top, bottom, 65f)) { q.FillRectangle(f, 0, 0, 1600, 1000); draw(q); }
                b.Save(Path.Combine(dir, "press", name + ".png"));
            }
        };
        Action<Graphics, bool, int, float, float, float, View> put = delegate(Graphics q, bool an, int i, float x, float y, float k, View w) { using (Bitmap f = Faces.Get(an, i).Render(w, k)) q.DrawImageUnscaled(f, (int)x, (int)y); };
        Color light = Color.FromArgb(232, 228, 218), sand = Color.FromArgb(196, 205, 200), night = Color.FromArgb(28, 36, 48), blue = Color.FromArgb(66, 84, 104);
        page("01-main", light, sand, delegate(Graphics q) { put(q, true, 0, 110, 170, 3.3f, v); put(q, false, 4, 850, 185, 2f, v); put(q, false, 14, 850, 535, 2f, v); });
        page("02-analog", light, sand, delegate(Graphics q) { for (int i = 0; i < 15; i++) put(q, true, i, 70 + i % 5 * 296, 65 + i / 5 * 296, 1.38f, v); });
        page("03-digital", night, blue, delegate(Graphics q) { for (int i = 0; i < 15; i++) put(q, false, i, 140 + i % 3 * 450, 50 + i / 3 * 183, 1.22f, v); });
        page("04-photo", light, sand, delegate(Graphics q) { put(q, true, 15, 130, 190, 3.1f, v); put(q, false, 15, 840, 330, 2.1f, v); });
        View timer = new View { Mode = Mode.Timer, Now = v.Now, Main = "04:32", Sec = "", Caption = "タイマー", Progress = .7, ShortDate = "" }, watch = new View { Mode = Mode.Stopwatch, Now = v.Now, Main = "01:24", Sec = "36", Caption = "ストップウォッチ", Progress = .4, Spin = .36, ShortDate = "" };
        page("05-timer-stopwatch", night, blue, delegate(Graphics q) { put(q, true, 12, 140, 205, 2.95f, timer); put(q, true, 1, 870, 205, 2.95f, watch); });
        foreach (KeyValuePair<string, int> t in new Dictionary<string, int> { { "analog-standard", 0 }, { "analog-school", 12 }, { "digital-patapata", 104 }, { "digital-nixie", 103 } })
            using (Bitmap f = Faces.Get(t.Value < 100, t.Value % 100).Render(v, t.Value < 100 ? 4 : 3)) f.Save(Path.Combine(dir, "press", "clear-" + t.Key + ".png"));
        Photo.Remove();
    }

    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr p, int kind);
    static int Gdi(Process p) { return GetGuiResources(p.Handle, 0); }
}
