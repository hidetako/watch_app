// Googleアカウントでログインし、カレンダー(共有されたものを含む)を読み取る
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

public class GoogleCalendar
{
    public string Id = "", Name = "";
}

// 設定に保存する内容。Secret はログインを続けるための鍵を暗号化したもの
public class GoogleAccount
{
    public string Name = "", Secret = "";
    public List<GoogleCalendar> Calendars = new List<GoogleCalendar>();
}

public static class Google
{
    const string Scope = "https://www.googleapis.com/auth/calendar.readonly"; // 読み取りだけ
    // 自動テストでは接続先を差し替える
    public static string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth", TokenUrl = "https://oauth2.googleapis.com/token",
        RevokeUrl = "https://oauth2.googleapis.com/revoke", ApiUrl = "https://www.googleapis.com/calendar/v3/";
    public static Action<string> OpenBrowser = Gadget.Browse;

    // アプリの登録番号。ビルドのときに埋め込む(1行目がID、2行目が秘密の値)
    public static string ClientId = Embedded(0), ClientSecret = Embedded(1);
    public static bool Available { get { return ClientId.Length > 0; } }

    static string Embedded(int line)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("google.txt"))
        {
            if (s == null) return "";
            string[] l = new StreamReader(s, Encoding.UTF8).ReadToEnd().Split('\n');
            return line < l.Length ? l[line].Trim() : "";
        }
    }

    static string accessToken, accessFor;
    static DateTime accessUntil;
    static readonly object gate = new object();

    static string Random()
    {
        byte[] b = new byte[32];
        using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b);
        return Web64(b);
    }
    static string Web64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

    static string Form(params string[] kv)
    {
        List<string> l = new List<string>();
        for (int i = 0; i < kv.Length; i += 2) if (!string.IsNullOrEmpty(kv[i + 1])) l.Add(kv[i] + "=" + Uri.EscapeDataString(kv[i + 1]));
        return string.Join("&", l);
    }

    static Dictionary<string, object> Call(string url, string post, string bearer)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
        q.UserAgent = "WatchApp/" + Updater.Current;
        q.Timeout = q.ReadWriteTimeout = 20000;
        if (bearer != null) q.Headers["Authorization"] = "Bearer " + bearer;
        try
        {
            if (post != null)
            {
                byte[] b = Encoding.UTF8.GetBytes(post);
                q.Method = "POST";
                q.ContentType = "application/x-www-form-urlencoded";
                q.ContentLength = b.Length;
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (HttpWebResponse p = (HttpWebResponse)q.GetResponse())
            using (StreamReader r = new StreamReader(p.GetResponseStream(), Encoding.UTF8))
                return Json(r.ReadToEnd());
        }
        catch (WebException e)
        {
            HttpWebResponse p = e.Response as HttpWebResponse;
            if (p == null) throw new Exception("Googleに接続できません。インターネットへの接続を確認してください。");
            string body;
            using (StreamReader r = new StreamReader(p.GetResponseStream(), Encoding.UTF8)) body = r.ReadToEnd();
            int code = (int)p.StatusCode;
            string after = p.Headers["Retry-After"];
            p.Close();
            if (body.Contains("invalid_grant") || code == 401) throw new Exception("Googleのログインが切れました。設定の「カレンダー」で、もう一度ログインしてください。");
            if (body.Contains("accessNotConfigured") || body.Contains("SERVICE_DISABLED")) throw new Exception("Google側でこのアプリのカレンダー機能が有効になっていません。アプリの管理者に連絡してください。");
            if (code == 429 || code == 503 || body.Contains("ateLimitExceeded")) throw new BusyException(after);
            if (code == 404) throw new Exception("カレンダーが見つかりません。共有が解除されていないか確認してください。");
            throw new Exception("Googleから読み込めません(エラー " + code + ")。時間をおいてもう一度お試しください。");
        }
    }

    static Dictionary<string, object> Json(string s)
    {
        return s.Trim().Length == 0 ? new Dictionary<string, object>() : (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(s);
    }
    static string Str(IDictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? o.ToString() : ""; }
    static Dictionary<string, object> Sub(IDictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) ? o as Dictionary<string, object> : null; }

    // ブラウザーでログインしてもらい、結果をこのPCの中だけで受け取る
    public class Login
    {
        TcpListener listener;
        volatile bool cancelled;

        public void Cancel() { cancelled = true; TcpListener l = listener; if (l != null) l.Stop(); }

        // 戻り値はログインを続けるための鍵。取り消されたら null
        public string Run()
        {
            string verifier = Random(), state = Random(), code;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string back = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
            try
            {
                if (cancelled) return null;
                byte[] hash;
                using (SHA256 h = SHA256.Create()) hash = h.ComputeHash(Encoding.ASCII.GetBytes(verifier));
                OpenBrowser(AuthUrl + "?" + Form("client_id", ClientId, "redirect_uri", back, "response_type", "code", "scope", Scope, "code_challenge", Web64(hash), "code_challenge_method", "S256", "state", state, "prompt", "consent select_account"));
                code = Wait(state);
            }
            catch (SocketException) { if (cancelled) return null; throw; }
            catch (ObjectDisposedException) { if (cancelled) return null; throw; }
            catch (InvalidOperationException) { if (cancelled) return null; throw; }
            finally { listener.Stop(); }
            Dictionary<string, object> t = Call(TokenUrl, Form("client_id", ClientId, "client_secret", ClientSecret, "code", code, "code_verifier", verifier, "grant_type", "authorization_code", "redirect_uri", back), null);
            if (!Str(t, "scope").Split(' ').Contains(Scope)) throw new Exception("カレンダーを見る許可がありませんでした。もう一度ログインし、カレンダーの項目にチェックを入れて進めてください。");
            string refresh = Str(t, "refresh_token");
            if (refresh.Length == 0) throw new Exception("ログインを完了できませんでした。もう一度お試しください。");
            Keep(refresh, t);
            return refresh;
        }

        string Wait(string state)
        {
            while (true)
            {
                using (TcpClient c = listener.AcceptTcpClient())
                {
                    c.ReceiveTimeout = c.SendTimeout = 5000;
                    Dictionary<string, string> q = new Dictionary<string, string>();
                    NetworkStream s = c.GetStream();
                    try
                    {
                        StreamReader r = new StreamReader(s, Encoding.ASCII);
                        string first = r.ReadLine() ?? "", line;
                        while (!string.IsNullOrEmpty(line = r.ReadLine())) { }
                        string[] p = first.Split(' ');
                        int m = p.Length > 1 ? p[1].IndexOf('?') : -1;
                        if (m >= 0) foreach (string kv in p[1].Substring(m + 1).Split('&')) { int e = kv.IndexOf('='); if (e > 0) q[kv.Substring(0, e)] = Uri.UnescapeDataString(kv.Substring(e + 1)); }
                        string got;
                        bool ours = q.TryGetValue("state", out got) && got == state && (q.ContainsKey("code") || q.ContainsKey("error"));
                        string text = !ours ? "このページは使えません。" : q.ContainsKey("code") ? "ログインを受け付けました。この画面を閉じて、時計ガジェットに戻ってください。" : "ログインは取り消されました。この画面を閉じてください。";
                        byte[] body = Encoding.UTF8.GetBytes("<!doctype html><html lang=ja><meta charset=utf-8><title>時計ガジェット</title><body style=\"font:18px sans-serif;margin:3em\">" + text);
                        byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (ours ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                        s.Write(head, 0, head.Length);
                        s.Write(body, 0, body.Length);
                        if (!ours) continue; // 別のプログラムなどからの接続は無視する
                    }
                    catch (IOException) { if (!q.ContainsKey("code")) continue; }
                    if (q.ContainsKey("code")) return q["code"];
                    throw new Exception("ログインが取り消されました。");
                }
            }
        }
    }

    static void Keep(string refresh, Dictionary<string, object> t)
    {
        int life;
        lock (gate)
        {
            accessFor = refresh;
            accessToken = Str(t, "access_token");
            accessUntil = DateTime.UtcNow.AddSeconds((int.TryParse(Str(t, "expires_in"), out life) ? life : 3600) - 120);
        }
    }

    static string Access(string refresh)
    {
        lock (gate) if (accessFor == refresh && DateTime.UtcNow < accessUntil) return accessToken;
        Keep(refresh, Call(TokenUrl, Form("client_id", ClientId, "client_secret", ClientSecret, "refresh_token", refresh, "grant_type", "refresh_token"), null));
        lock (gate) return accessToken;
    }

    static IEnumerable<Dictionary<string, object>> Items(string refresh, string path)
    {
        string page = "";
        do
        {
            Dictionary<string, object> d = Call(ApiUrl + path + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : ""), null, Access(refresh));
            object items;
            if (d.TryGetValue("items", out items)) foreach (object o in (IEnumerable)items) yield return (Dictionary<string, object>)o;
            page = Str(d, "nextPageToken");
        }
        while (page.Length > 0);
    }

    // 自分のカレンダーを先頭にした一覧。account には自分のカレンダーのID(メールアドレス)を返す
    public static List<GoogleCalendar> Calendars(string refresh, out string account)
    {
        List<Dictionary<string, object>> l = Items(refresh, "users/me/calendarList?maxResults=250").ToList();
        Dictionary<string, object> me = l.FirstOrDefault(d => Str(d, "primary") == "True");
        account = Str(me, "id");
        return l.OrderBy(d => d == me ? 0 : Str(d, "accessRole") == "owner" ? 1 : 2)
            .Select(d => new GoogleCalendar { Id = Str(d, "id"), Name = Str(d, "summaryOverride").Length > 0 ? Str(d, "summaryOverride") : Str(d, "summary") }).ToList();
    }

    public static List<CalEvent> Events(string refresh, string id, DateTime from, DateTime to)
    {
        const string utc = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        List<CalEvent> list = new List<CalEvent>();
        foreach (Dictionary<string, object> d in Items(refresh, "calendars/" + Uri.EscapeDataString(id) + "/events?singleEvents=true&orderBy=startTime&maxResults=250&timeMin=" + from.ToUniversalTime().ToString(utc, CultureInfo.InvariantCulture) + "&timeMax=" + to.ToUniversalTime().ToString(utc, CultureInfo.InvariantCulture)))
        {
            Dictionary<string, object> s = Sub(d, "start"), e = Sub(d, "end");
            if (Str(d, "status") == "cancelled" || s == null || e == null || Declined(d)) continue;
            bool all = Str(s, "date").Length > 0;
            DateTime a = Time(s, all), b = Time(e, all);
            if (a >= to || (a == b ? a < from : b <= from)) continue;
            // 「予定の有無だけ」の共有では題名が来ない
            list.Add(new CalEvent { Title = Str(d, "summary").Length > 0 ? Str(d, "summary") : "予定あり", Place = Str(d, "location").Replace("\r", "").Replace('\n', ' '), Start = a, End = b, AllDay = all });
        }
        return list;
    }

    static DateTime Time(Dictionary<string, object> d, bool all)
    {
        if (all) return DateTime.ParseExact(Str(d, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return DateTime.SpecifyKind(DateTimeOffset.Parse(Str(d, "dateTime"), CultureInfo.InvariantCulture).LocalDateTime, DateTimeKind.Unspecified);
    }

    // 自分が「欠席」と答えた予定は出さない
    static bool Declined(Dictionary<string, object> d)
    {
        object o;
        return d.TryGetValue("attendees", out o) && ((IEnumerable)o).OfType<Dictionary<string, object>>().Any(a => Str(a, "self") == "True" && Str(a, "responseStatus") == "declined");
    }

    public static void Logout(string refresh)
    {
        lock (gate) accessFor = null;
        Call(RevokeUrl, Form("token", refresh), null);
    }
}
