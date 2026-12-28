// Googleカレンダーなどの iCal 形式(.ics)を読み込む
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

public class CalEvent
{
    public string Title = "", Place = "";
    public DateTime Start, End;     // このPCの時刻
    public bool AllDay;
}

// 読み込みの回数を減らすように、相手側に言われた(エラー 429 など)
public class BusyException : Exception
{
    public readonly TimeSpan After; // 相手が指定した待ち時間。なければ 0

    public BusyException(string after) : base("読み込みの回数が多いため、相手側で一時的に止められています(エラー 429)。時間をおいてもう一度お試しください。")
    {
        int seconds;
        DateTime until;
        if (int.TryParse(after, out seconds)) After = TimeSpan.FromSeconds(Math.Max(0, Math.Min(86400, seconds)));
        else if (DateTime.TryParse(after, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out until))
            After = TimeSpan.FromSeconds(Math.Max(0, Math.Min(86400, (until - DateTime.UtcNow).TotalSeconds)));
    }
}

// 取り込むカレンダー1つ分。いつ読みに行くかと、前に読めた予定を持つ
public class CalSource
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    static readonly Random random = new Random();

    public string Key, Name, Error = "";
    public Func<List<CalEvent>> Fetch;          // 相手から読む
    public delegate List<CalEvent> Kept(out DateTime read);
    public Kept Cache;                          // 前回の控えから読む。なければ null を返す
    public List<CalEvent> Events;
    public DateTime Read, Tried, Next;          // 最後に読めた時刻、最後に試した時刻、次に読む時刻
    int busy;                                   // 続けて断られた回数

    // 手動のときはすぐに読む。ただし断られている間は、10分に1回まで
    public bool Due(DateTime now, bool manual)
    {
        return now >= Next || manual && (busy == 0 || now - Tried >= TimeSpan.FromMinutes(10));
    }

    // 何台ものPCが同じ時刻に読みに行かないように、少しずらす
    static TimeSpan About(TimeSpan t) { lock (random) return TimeSpan.FromTicks((long)(t.Ticks * (.85 + random.NextDouble() * .3))); }

    // 控えから読めたとき。前に読んだ時刻から数えて、次に読む時刻を決める
    public void Restored(List<CalEvent> e, DateTime read) { Events = e; Read = read; Next = read + About(Every); }

    public void Done(DateTime now, List<CalEvent> e, Exception x)
    {
        Tried = now;
        if (x == null) { Events = e; Read = now; busy = 0; Error = ""; Next = now + About(Every); return; }
        BusyException b = x as BusyException;
        if (b == null) { Error = x.Message; Next = now.AddMinutes(10); return; }
        // 断られるたびに、待つ時間を 1、2、4、6時間と延ばす
        TimeSpan wait = TimeSpan.FromHours(Math.Min(6, 1 << Math.Min(busy++, 3)));
        Next = now + About(wait);
        if (Next < now + b.After) Next = now + b.After;
        Error = "読み込みの回数が多いため、相手側で一時的に止められています。" + Next.ToString("M/d H:mm") + " ごろに自動で読み直します。" + (Events == null ? "" : "それまでは、前に読んだ予定を表示します。");
    }
}

public static class ICal
{
    // ---- 前回の控え。URLと同じ方法で暗号化して保存する ----

    static string Folder { get { return Path.Combine(Config.Folder, "calendar"); } }

    static string CacheFile(string url)
    {
        using (SHA256 h = SHA256.Create()) return Path.Combine(Folder, BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(url)), 0, 12).Replace("-", "").ToLowerInvariant());
    }

    public static string Fetch(string url)
    {
        string text = Download(url);
        Read(text, DateTime.Today, DateTime.Today.AddDays(1)); // カレンダーとして読めないものは控えにしない
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(CacheFile(url), Feed.Lock(text));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return text;
    }

    public static string Cached(string url, out DateTime read)
    {
        string file = CacheFile(url);
        read = File.GetLastWriteTime(file);
        if (!File.Exists(file) || read > DateTime.Now) return null;
        try { return Feed.Open(File.ReadAllText(file)); }
        catch (Exception) { return null; } // 壊れた控えは使わない
    }

    // 使わなくなったカレンダーの控えを消す
    public static void Keep(IEnumerable<string> urls)
    {
        if (!Directory.Exists(Folder)) return;
        HashSet<string> keep = new HashSet<string>(urls.Select(CacheFile));
        foreach (string f in Directory.GetFiles(Folder)) if (!keep.Contains(f)) try { File.Delete(f); } catch (IOException) { }
    }

    class Prop
    {
        public string Name, Value;
        public Dictionary<string, string> Params = new Dictionary<string, string>();
    }

    // 終日の予定は日付だけ、それ以外は予定に設定された地域の時刻で持つ
    class Stamp
    {
        public DateTime Local;
        public TimeZoneInfo Zone;   // null は「どの地域でも同じ時刻」
        public bool DateOnly;

        public DateTime Pc(DateTime t)
        {
            if (DateOnly || Zone == null) return DateTime.SpecifyKind(t, DateTimeKind.Unspecified);
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(Utc(t), TimeZoneInfo.Local), DateTimeKind.Unspecified);
        }
        public DateTime Utc(DateTime t)
        {
            t = DateTime.SpecifyKind(t, DateTimeKind.Unspecified);
            TimeZoneInfo z = Zone ?? TimeZoneInfo.Local;
            if (z.IsInvalidTime(t)) t = t.AddHours(1); // 夏時間の切り替えで存在しない時刻
            return TimeZoneInfo.ConvertTimeToUtc(t, z);
        }
    }

    class Item
    {
        public string Uid = "", Title = "(無題)", Place = "", Rule;
        public Stamp Start, End, Id;
        public TimeSpan? Duration;
        public List<Stamp> Except = new List<Stamp>(), Extra = new List<Stamp>();
        public bool Cancelled;
    }

    static readonly Dictionary<string, string> zones = new Dictionary<string, string>
    {
        { "Asia/Tokyo", "Tokyo Standard Time" }, { "Japan", "Tokyo Standard Time" }, { "Asia/Seoul", "Korea Standard Time" }, { "Asia/Shanghai", "China Standard Time" },
        { "Asia/Hong_Kong", "China Standard Time" }, { "Asia/Taipei", "Taipei Standard Time" }, { "Asia/Singapore", "Singapore Standard Time" }, { "Asia/Manila", "Singapore Standard Time" },
        { "Asia/Bangkok", "SE Asia Standard Time" }, { "Asia/Jakarta", "SE Asia Standard Time" }, { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" }, { "Asia/Kolkata", "India Standard Time" },
        { "Asia/Calcutta", "India Standard Time" }, { "Asia/Dubai", "Arabian Standard Time" }, { "Australia/Sydney", "AUS Eastern Standard Time" }, { "Pacific/Auckland", "New Zealand Standard Time" },
        { "Pacific/Honolulu", "Hawaiian Standard Time" }, { "America/Los_Angeles", "Pacific Standard Time" }, { "America/Denver", "Mountain Standard Time" }, { "America/Chicago", "Central Standard Time" },
        { "America/New_York", "Eastern Standard Time" }, { "America/Toronto", "Eastern Standard Time" }, { "America/Sao_Paulo", "E. South America Standard Time" },
        { "Europe/London", "GMT Standard Time" }, { "Europe/Dublin", "GMT Standard Time" }, { "Europe/Paris", "Romance Standard Time" }, { "Europe/Madrid", "Romance Standard Time" },
        { "Europe/Brussels", "Romance Standard Time" }, { "Europe/Berlin", "W. Europe Standard Time" }, { "Europe/Rome", "W. Europe Standard Time" }, { "Europe/Amsterdam", "W. Europe Standard Time" },
        { "Europe/Zurich", "W. Europe Standard Time" }, { "Europe/Vienna", "W. Europe Standard Time" }, { "Europe/Stockholm", "W. Europe Standard Time" }, { "Europe/Moscow", "Russian Standard Time" }
    };

    static TimeZoneInfo Zone(string id, Dictionary<string, TimeSpan> offsets)
    {
        if (id == "UTC" || id == "Etc/UTC" || id == "GMT" || id == "Etc/GMT") return TimeZoneInfo.Utc;
        string win;
        foreach (string n in new[] { zones.TryGetValue(id, out win) ? win : id, id })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(n); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        TimeSpan o;
        // 名前を知らない地域は、ファイルに書かれている標準時との差を使う
        return offsets.TryGetValue(id, out o) ? TimeZoneInfo.CreateCustomTimeZone(id, o, id, id) : TimeZoneInfo.Local;
    }

    static List<string> Unfold(string text)
    {
        List<string> lines = new List<string>();
        foreach (string l in text.Replace("\r\n", "\n").Split('\n'))
            if (l.Length > 0 && (l[0] == ' ' || l[0] == '\t') && lines.Count > 0) lines[lines.Count - 1] += l.Substring(1);
            else lines.Add(l);
        return lines;
    }

    static Prop Split(string line)
    {
        List<string> parts = new List<string>();
        bool quote = false;
        int from = 0, i = 0;
        for (; i < line.Length; i++)
        {
            if (line[i] == '"') quote = !quote;
            else if (!quote && (line[i] == ';' || line[i] == ':'))
            {
                parts.Add(line.Substring(from, i - from));
                from = i + 1;
                if (line[i] == ':') break;
            }
        }
        if (parts.Count == 0 || i >= line.Length) return null;
        Prop p = new Prop { Name = parts[0].ToUpperInvariant(), Value = line.Substring(from) };
        foreach (string s in parts.Skip(1))
        {
            int e = s.IndexOf('=');
            if (e > 0) p.Params[s.Substring(0, e).ToUpperInvariant()] = s.Substring(e + 1).Trim('"');
        }
        return p;
    }

    static string Plain(string s)
    {
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length) { b.Append(s[i]); continue; }
            i++;
            b.Append(s[i] == 'n' || s[i] == 'N' ? ' ' : s[i]);
        }
        return b.ToString().Trim();
    }

    static Stamp Time(string v, string tzid, Dictionary<string, TimeSpan> offsets)
    {
        v = v.Trim();
        DateTime t;
        if (DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return new Stamp { Local = t, DateOnly = true };
        bool z = v.EndsWith("Z");
        t = DateTime.ParseExact(z ? v.Substring(0, v.Length - 1) : v, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        return new Stamp { Local = t, Zone = z ? TimeZoneInfo.Utc : tzid == null ? null : Zone(tzid, offsets) };
    }

    static Stamp Time(Prop p, Dictionary<string, TimeSpan> offsets)
    {
        string z;
        return Time(p.Value, p.Params.TryGetValue("TZID", out z) ? z : null, offsets);
    }

    static TimeSpan Offset(string v)
    {
        int s = v.StartsWith("-") ? -1 : 1;
        v = v.TrimStart('+', '-');
        return new TimeSpan(s * int.Parse(v.Substring(0, 2)), s * int.Parse(v.Substring(2, 2)), 0);
    }

    // from 以降に終わり、to より前に始まる予定を返す(このPCの時刻)
    public static List<CalEvent> Read(string text, DateTime from, DateTime to)
    {
        if (!text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            throw new Exception("カレンダーのデータではありません。「iCal形式の非公開URL」か確認してください。");
        Dictionary<string, TimeSpan> offsets = new Dictionary<string, TimeSpan>();
        List<List<Prop>> blocks = new List<List<Prop>>();
        List<Prop> cur = null;
        string zone = null;
        bool standard = false;
        int nested = 0;
        foreach (string line in Unfold(text))
        {
            Prop p = Split(line);
            if (p == null) continue;
            string v = p.Value.Trim().ToUpperInvariant();
            if (p.Name == "BEGIN")
            {
                if (v == "VEVENT") { cur = new List<Prop>(); nested = 0; }
                else if (cur != null) nested++;
                else if (v == "VTIMEZONE") zone = "";
                else standard = v == "STANDARD";
            }
            else if (p.Name == "END")
            {
                if (v == "VEVENT" && cur != null) { blocks.Add(cur); cur = null; }
                else if (cur != null) nested--;
                else if (v == "VTIMEZONE") zone = null;
                else standard = false;
            }
            else if (cur != null) { if (nested == 0) cur.Add(p); } // 予定の中の通知設定(VALARM)は読まない
            else if (zone != null)
            {
                if (p.Name == "TZID") zone = p.Value;
                else if (p.Name == "TZOFFSETTO" && standard && p.Value.Length >= 5) offsets[zone] = Offset(p.Value);
            }
        }

        List<Item> items = new List<Item>();
        foreach (List<Prop> b in blocks)
        {
            try { items.Add(ToItem(b, offsets)); }
            catch (FormatException) { } // 読めない予定だけ飛ばす
            catch (ArgumentException) { }
        }
        items.RemoveAll(i => i.Start == null);

        List<CalEvent> list = new List<CalEvent>();
        HashSet<string> moved = new HashSet<string>(items.Where(i => i.Id != null).Select(i => Key(i.Uid, i.Id, i.Id.Local)));
        foreach (Item i in items)
        {
            if (i.Cancelled) continue;
            TimeSpan len = i.Duration ?? (i.End != null ? (i.Start.DateOnly ? i.End.Local - i.Start.Local : i.End.Utc(i.End.Local) - i.Start.Utc(i.Start.Local)) : i.Start.DateOnly ? TimeSpan.FromDays(1) : TimeSpan.Zero);
            if (len < TimeSpan.Zero) len = TimeSpan.Zero;
            HashSet<string> skip = new HashSet<string>(i.Except.Select(x => Key("", x, x.Local)));
            IEnumerable<DateTime> starts = i.Id != null || i.Rule == null ? new[] { i.Start.Local } : Expand(i.Start, i.Rule, to.AddDays(2));
            HashSet<DateTime> used = new HashSet<DateTime>();
            foreach (DateTime s in starts.Concat(i.Extra.Select(x => x.DateOnly || i.Start.Zone == null ? x.Local : TimeZoneInfo.ConvertTimeFromUtc(x.Utc(x.Local), i.Start.Zone))))
            {
                DateTime begin = i.Start.Pc(s), end = begin + len;
                if (begin >= to || (len == TimeSpan.Zero ? begin < from : end <= from) || !used.Add(s)) continue;
                if (skip.Contains(Key("", i.Start, s)) || i.Id == null && moved.Contains(Key(i.Uid, i.Start, s))) continue;
                list.Add(new CalEvent { Title = i.Title, Place = i.Place, Start = begin, End = end, AllDay = i.Start.DateOnly });
            }
        }
        return Sort(list);
    }

    public static List<CalEvent> Sort(IEnumerable<CalEvent> e)
    {
        return e.OrderBy(x => x.Start).ThenByDescending(x => x.AllDay).ThenBy(x => x.Title, StringComparer.Ordinal).ToList();
    }

    static string Key(string uid, Stamp z, DateTime t)
    {
        return uid + "|" + (z.DateOnly ? t.ToString("yyyyMMdd") : z.Utc(t).ToString("yyyyMMddHHmmss"));
    }

    static Item ToItem(List<Prop> b, Dictionary<string, TimeSpan> offsets)
    {
        Item i = new Item();
        foreach (Prop p in b)
        {
            string z;
            switch (p.Name)
            {
                case "UID": i.Uid = p.Value; break;
                case "SUMMARY": if (Plain(p.Value).Length > 0) i.Title = Plain(p.Value); break;
                case "LOCATION": i.Place = Plain(p.Value); break;
                case "DTSTART": i.Start = Time(p, offsets); break;
                case "DTEND": i.End = Time(p, offsets); break;
                case "DURATION": i.Duration = System.Xml.XmlConvert.ToTimeSpan(p.Value.Contains("W") ? "P" + int.Parse(p.Value.Trim('+', 'P', 'W')) * 7 + "D" : p.Value.TrimStart('+')); break;
                case "RRULE": i.Rule = p.Value; break;
                case "RECURRENCE-ID": i.Id = Time(p, offsets); break;
                case "STATUS": i.Cancelled = p.Value.Trim().ToUpperInvariant() == "CANCELLED"; break;
                case "EXDATE":
                case "RDATE":
                    foreach (string v in p.Value.Split(','))
                        (p.Name == "EXDATE" ? i.Except : i.Extra).Add(Time(v.Split('/')[0], p.Params.TryGetValue("TZID", out z) ? z : null, offsets));
                    break;
            }
        }
        return i;
    }

    static readonly string[] days = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    // 繰り返しの予定の開始日時を、stop まで順に返す
    static IEnumerable<DateTime> Expand(Stamp start, string rule, DateTime stop)
    {
        Dictionary<string, string> r = new Dictionary<string, string>();
        foreach (string s in rule.ToUpperInvariant().Split(';')) { string[] kv = s.Split('='); if (kv.Length == 2) r[kv[0].Trim()] = kv[1].Trim(); }
        Func<string, List<string>> get = k => r.ContainsKey(k) ? r[k].Split(',').ToList() : new List<string>();
        string freq = get("FREQ").FirstOrDefault() ?? "";
        int step = r.ContainsKey("INTERVAL") ? Math.Max(1, int.Parse(r["INTERVAL"])) : 1;
        int left = r.ContainsKey("COUNT") ? int.Parse(r["COUNT"]) : int.MaxValue;
        Stamp until = r.ContainsKey("UNTIL") ? Time(r["UNTIL"], null, null) : null;
        List<int> months = get("BYMONTH").Select(int.Parse).ToList(), mdays = get("BYMONTHDAY").Select(int.Parse).ToList(), pos = get("BYSETPOS").Select(int.Parse).ToList();
        List<KeyValuePair<int, int>> wdays = get("BYDAY").Select(d => new KeyValuePair<int, int>(Array.IndexOf(days, d.Substring(d.Length - 2)), d.Length > 2 ? int.Parse(d.Substring(0, d.Length - 2)) : 0)).ToList();
        int wkst = r.ContainsKey("WKST") ? Array.IndexOf(days, r["WKST"]) : 1;
        DateTime first = start.Local.Date;
        TimeSpan clock = start.Local.TimeOfDay;

        if (freq != "DAILY" && freq != "WEEKLY" && freq != "MONTHLY" && freq != "YEARLY") { yield return start.Local; yield break; }
        for (int n = 0; n < 40000; n++)
        {
            List<DateTime> c = new List<DateTime>();
            DateTime head;
            if (freq == "DAILY")
            {
                head = first.AddDays((double)n * step);
                if (wdays.Count == 0 || wdays.Any(d => d.Key == (int)head.DayOfWeek)) c.Add(head);
                if (mdays.Count > 0) c.RemoveAll(d => !mdays.Contains(d.Day) && !mdays.Contains(d.Day - DateTime.DaysInMonth(d.Year, d.Month) - 1));
            }
            else if (freq == "WEEKLY")
            {
                head = first.AddDays(-(((int)first.DayOfWeek - wkst + 7) % 7) + 7.0 * n * step);
                for (int d = 0; d < 7; d++)
                {
                    DateTime t = head.AddDays(d);
                    if (wdays.Count == 0 ? t.DayOfWeek == first.DayOfWeek : wdays.Any(w => w.Key == (int)t.DayOfWeek)) c.Add(t);
                }
            }
            else if (freq == "MONTHLY")
            {
                head = new DateTime(first.Year, first.Month, 1).AddMonths(n * step);
                c = InMonth(head, wdays, mdays, first.Day);
            }
            else
            {
                if (first.Year + n * step > 9998) yield break;
                head = new DateTime(first.Year + n * step, 1, 1);
                foreach (int m in months.Count > 0 ? months : new List<int> { first.Month }) c.AddRange(InMonth(new DateTime(head.Year, m, 1), wdays, mdays, first.Day));
            }
            if (head > stop) yield break;
            if (months.Count > 0) c.RemoveAll(d => !months.Contains(d.Month));
            c.Sort();
            if (pos.Count > 0) c = pos.Select(p => p > 0 ? p - 1 : c.Count + p).Where(p => p >= 0 && p < c.Count).Distinct().OrderBy(p => p).Select(p => c[p]).ToList();
            foreach (DateTime d in c)
            {
                if (d < first) continue;
                DateTime t = d + clock;
                if (until != null && (until.DateOnly || start.DateOnly ? d > until.Local.Date : start.Utc(t) > until.Utc(until.Local))) yield break;
                if (left-- <= 0) yield break;
                yield return t;
            }
        }
    }

    static List<DateTime> InMonth(DateTime m, List<KeyValuePair<int, int>> wdays, List<int> mdays, int day)
    {
        int len = DateTime.DaysInMonth(m.Year, m.Month);
        IEnumerable<DateTime> all = Enumerable.Range(0, len).Select(i => m.AddDays(i));
        if (mdays.Count > 0) all = all.Where(d => mdays.Contains(d.Day) || mdays.Contains(d.Day - len - 1));
        if (wdays.Count > 0) all = all.Where(d => wdays.Any(w => w.Key == (int)d.DayOfWeek && (w.Value == 0 || w.Value == (d.Day + 6) / 7 || w.Value == -((len - d.Day) / 7 + 1))));
        if (mdays.Count == 0 && wdays.Count == 0) all = all.Where(d => d.Day == day);
        return all.ToList();
    }

    public static string CheckUrl(string url)
    {
        url = url.Trim();
        if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(9);
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https") throw new Exception("https:// で始まるURLを貼り付けてください。");
        if (u.Host == "calendar.google.com" && !u.AbsolutePath.EndsWith(".ics")) throw new Exception("これはカレンダーの画面のURLです。設定画面の「iCal形式の非公開URL」(末尾が .ics)を貼り付けてください。");
        return u.AbsoluteUri;
    }

    public static string Download(string url)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
        q.UserAgent = "WatchApp/" + Updater.Current;
        q.AutomaticDecompression = DecompressionMethods.GZip;
        q.Timeout = q.ReadWriteTimeout = 20000;
        // 非公開URLは合い鍵と同じなので、エラーの文面に出さない
        try
        {
            using (HttpWebResponse p = (HttpWebResponse)q.GetResponse())
            using (StreamReader r = new StreamReader(p.GetResponseStream(), Encoding.UTF8)) return r.ReadToEnd();
        }
        catch (WebException e)
        {
            HttpWebResponse p = e.Response as HttpWebResponse;
            if (p == null) throw new Exception("カレンダーに接続できません。インターネットへの接続を確認してください。");
            int code = (int)p.StatusCode;
            string after = p.Headers["Retry-After"];
            p.Close();
            if (code == 429 || code == 503) throw new BusyException(after);
            throw new Exception(code == 404 || code == 403 ? "カレンダーが見つかりません。URLが正しいか、リセットされていないか確認してください。" : "カレンダーを取得できません(エラー " + code + ")。");
        }
    }
}
