using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DiceDare
{
    public class BiliException : Exception
    {
        public BiliException(string m) : base(m) { }
    }

    public static class Json
    {
        static readonly JavaScriptSerializer S = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        public static object Parse(string s) { return S.DeserializeObject(s); }
        public static string Write(object o) { return S.Serialize(o); }
        public static T To<T>(string s) { return S.Deserialize<T>(s); }

        public static object Get(object o, params object[] path)
        {
            foreach (var p in path)
            {
                if (o == null) return null;
                var key = p as string;
                if (key != null)
                {
                    var d = o as IDictionary<string, object>;
                    if (d == null || !d.TryGetValue(key, out o)) return null;
                }
                else
                {
                    int i = (int)p;
                    var a = o as object[];
                    if (a != null) { if (i < 0 || i >= a.Length) return null; o = a[i]; continue; }
                    var l = o as System.Collections.IList;
                    if (l == null || i < 0 || i >= l.Count) return null;
                    o = l[i];
                }
            }
            return o;
        }

        public static string Str(object o, params object[] path)
        {
            var v = Get(o, path);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static long Long(object o, params object[] path)
        {
            var v = Get(o, path);
            if (v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { long r; long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out r); return r; }
        }

        public static bool Bool(object o, params object[] path)
        {
            var v = Get(o, path);
            if (v is bool) return (bool)v;
            return false;
        }
    }

    /// <summary>网络模式：auto 自动（系统代理与直连之间自动切换）/ direct 直连 / system 系统代理。</summary>
    public static class NetMode
    {
        public static volatile string Mode = "auto";
        public static volatile bool AutoUseProxy = true;

        public static IWebProxy Proxy()
        {
            bool useProxy = Mode == "system" || (Mode != "direct" && AutoUseProxy);
            if (!useProxy) return null;
            var p = WebRequest.GetSystemWebProxy();
            p.Credentials = CredentialCache.DefaultCredentials;
            return p;
        }

        public static string Label()
        {
            if (Mode == "direct") return "直连";
            if (Mode == "system") return "系统代理";
            return "自动·" + (AutoUseProxy ? "系统代理" : "直连");
        }

        public static string Name(string mode) { return mode == "direct" ? "直连" : mode == "system" ? "系统代理" : "自动"; }
    }

    /// <summary>HTTP with a simple cookie jar that is safe for B站's comma-containing cookie values.</summary>
    public class BiliHttp
    {
        public const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";
        readonly object gate = new object();
        readonly Dictionary<string, string> jar = new Dictionary<string, string>(StringComparer.Ordinal);

        public string Cookie(string name)
        {
            lock (gate) { string v; return jar.TryGetValue(name, out v) ? v : null; }
        }

        public void SetCookie(string name, string value)
        {
            lock (gate) { if (value == null) jar.Remove(name); else jar[name] = value; }
        }

        public Dictionary<string, string> Snapshot()
        {
            lock (gate) return new Dictionary<string, string>(jar);
        }

        public void Restore(IDictionary<string, string> c)
        {
            lock (gate) { jar.Clear(); foreach (var kv in c) jar[kv.Key] = kv.Value; }
        }

        public void ClearLogin()
        {
            lock (gate)
            {
                foreach (var k in new[] { "SESSDATA", "bili_jct", "DedeUserID", "DedeUserID__ckMd5", "sid" }) jar.Remove(k);
            }
        }

        static string SafeValue(string v) { return (v ?? "").Replace(",", "%2C").Replace(";", "%3B"); }

        public string Get(string url, string referer)
        {
            var uri = new Uri(url);
            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent = UA;
            req.Referer = referer ?? "https://live.bilibili.com/";
            req.Accept = "application/json, text/plain, */*";
            req.Headers["Accept-Language"] = "zh-CN,zh;q=0.9";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var cc = new CookieContainer();
            lock (gate)
            {
                foreach (var kv in jar)
                {
                    try { cc.Add(new System.Net.Cookie(kv.Key, SafeValue(kv.Value), "/", uri.Host)); } catch { }
                }
            }
            req.CookieContainer = cc;
            req.Proxy = NetMode.Proxy();
            HttpWebResponse resp = null;
            try
            {
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException ex)
                {
                    resp = ex.Response as HttpWebResponse;
                    if (resp == null) throw;
                }
                lock (gate)
                {
                    foreach (System.Net.Cookie c in resp.Cookies)
                    {
                        if (c.Expired || string.IsNullOrEmpty(c.Value) || c.Value == "deleted") jar.Remove(c.Name);
                        else jar[c.Name] = c.Value;
                    }
                }
                string body;
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = r.ReadToEnd();
                int code = (int)resp.StatusCode;
                if (code >= 400 && !body.TrimStart().StartsWith("{"))
                {
                    if (code == 412) throw new BiliException("B站暂时拦截了请求（HTTP 412 风控），请过几分钟再试");
                    throw new BiliException("B站接口返回 HTTP " + code + "，请稍后重试");
                }
                return body;
            }
            finally { if (resp != null) resp.Close(); }
        }

        public object GetJson(string url, string referer)
        {
            var text = Get(url, referer);
            try { return Json.Parse(text); }
            catch { throw new BiliException("B站接口返回了无法识别的内容"); }
        }
    }

    public static class Wbi
    {
        static readonly int[] Tab = {
            46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35, 27, 43, 5, 49,
            33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13, 37, 48, 7, 16, 24, 55, 40,
            61, 26, 17, 0, 1, 60, 51, 30, 4, 22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11,
            36, 20, 34, 44, 52 };

        public static string MixinKey(string orig)
        {
            var sb = new StringBuilder();
            foreach (var i in Tab) if (i < orig.Length) sb.Append(orig[i]);
            var s = sb.ToString();
            return s.Length > 32 ? s.Substring(0, 32) : s;
        }

        public static string KeyFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            var name = url.Substring(url.LastIndexOf('/') + 1);
            int dot = name.IndexOf('.');
            return dot >= 0 ? name.Substring(0, dot) : name;
        }

        public static string Sign(IDictionary<string, string> p, string imgKey, string subKey, long wts)
        {
            var mixin = MixinKey(imgKey + subKey);
            var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in p) all[kv.Key] = kv.Value;
            all["wts"] = wts.ToString(CultureInfo.InvariantCulture);
            var q = string.Join("&", all.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(Regex.Replace(kv.Value ?? "", "[!'()*]", ""))));
            return q + "&w_rid=" + Md5Hex(q + mixin);
        }

        public static string Md5Hex(string s)
        {
            using (var md5 = MD5.Create())
            {
                var h = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder();
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    public class LoginInfo
    {
        public bool LoggedIn;
        public long Mid;
        public string Name = "";
        public string ImgKey = "";
        public string SubKey = "";
    }

    /// <summary>B站 account + API session. Login cookies are stored encrypted for the current Windows user.</summary>
    public class BiliSession
    {
        public readonly BiliHttp Http = new BiliHttp();
        readonly string file;
        public LoginInfo Info = new LoginInfo();

        public BiliSession(string file)
        {
            this.file = file;
            Load();
        }

        void Load()
        {
            try
            {
                if (!File.Exists(file)) return;
                var enc = File.ReadAllBytes(file);
                var raw = ProtectedData.Unprotect(enc, Encoding.UTF8.GetBytes("DiceDare.v1"), DataProtectionScope.CurrentUser);
                var d = Json.To<Dictionary<string, string>>(Encoding.UTF8.GetString(raw));
                if (d != null) Http.Restore(d);
            }
            catch (Exception ex) { CrashLog.Write("读取登录信息", ex); }
        }

        public void Save()
        {
            try
            {
                var raw = Encoding.UTF8.GetBytes(Json.Write(Http.Snapshot()));
                var enc = ProtectedData.Protect(raw, Encoding.UTF8.GetBytes("DiceDare.v1"), DataProtectionScope.CurrentUser);
                File.WriteAllBytes(file, enc);
            }
            catch (Exception ex) { CrashLog.Write("保存登录信息", ex); }
        }

        public bool HasLoginCookie { get { return !string.IsNullOrEmpty(Http.Cookie("SESSDATA")); } }

        public void Logout()
        {
            Http.ClearLogin();
            Info = new LoginInfo();
            Save();
        }

        public void EnsureBuvid()
        {
            if (!string.IsNullOrEmpty(Http.Cookie("buvid3"))) return;
            try
            {
                var j = Http.GetJson("https://api.bilibili.com/x/frontend/finger/spi", "https://www.bilibili.com/");
                var b3 = Json.Str(j, "data", "b_3");
                var b4 = Json.Str(j, "data", "b_4");
                if (!string.IsNullOrEmpty(b3)) Http.SetCookie("buvid3", b3);
                if (!string.IsNullOrEmpty(b4)) Http.SetCookie("buvid4", b4);
            }
            catch { }
            if (string.IsNullOrEmpty(Http.Cookie("buvid3")))
            {
                var rnd = new Random();
                Http.SetCookie("buvid3", Guid.NewGuid().ToString().ToUpperInvariant() + rnd.Next(10000, 99999) + "infoc");
            }
            Save();
        }

        /// <summary>Reads login state and WBI keys from /nav (works without login).</summary>
        public LoginInfo RefreshNav()
        {
            var j = Http.GetJson("https://api.bilibili.com/x/web-interface/nav", "https://www.bilibili.com/");
            var info = new LoginInfo();
            info.LoggedIn = Json.Long(j, "code") == 0 && Json.Bool(j, "data", "isLogin");
            info.Mid = info.LoggedIn ? Json.Long(j, "data", "mid") : 0;
            info.Name = info.LoggedIn ? (Json.Str(j, "data", "uname") ?? "") : "";
            info.ImgKey = Wbi.KeyFromUrl(Json.Str(j, "data", "wbi_img", "img_url"));
            info.SubKey = Wbi.KeyFromUrl(Json.Str(j, "data", "wbi_img", "sub_url"));
            if (info.ImgKey.Length == 0 || info.SubKey.Length == 0) throw new BiliException("未能取得B站签名参数，请稍后重试");
            Info = info;
            return info;
        }

        public static long ParseRoom(string input)
        {
            input = (input ?? "").Trim();
            var m = Regex.Match(input, @"live\.bilibili\.com/(?:h5/|blanc/)?(\d+)");
            if (m.Success) return long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            m = Regex.Match(input, @"^\d{1,15}$");
            if (m.Success) return long.Parse(input, CultureInfo.InvariantCulture);
            return 0;
        }

        public long ResolveRoom(long id)
        {
            var j = Http.GetJson("https://api.live.bilibili.com/room/v1/Room/room_init?id=" + id, "https://live.bilibili.com/");
            var code = Json.Long(j, "code");
            if (code != 0)
            {
                var msg = Json.Str(j, "msg") ?? Json.Str(j, "message") ?? "";
                throw new BiliException("直播间号无效（" + code + " " + msg + "）");
            }
            var real = Json.Long(j, "data", "room_id");
            return real > 0 ? real : id;
        }

        public class DanmuInfo
        {
            public string Token;
            public List<string> Hosts = new List<string>();
        }

        public DanmuInfo GetDanmuInfo(long realRoom)
        {
            var p = new Dictionary<string, string> { { "id", realRoom.ToString(CultureInfo.InvariantCulture) }, { "type", "0" }, { "web_location", "444.8" } };
            var wts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var q = Wbi.Sign(p, Info.ImgKey, Info.SubKey, wts);
            var j = Http.GetJson("https://api.live.bilibili.com/xlive/web-room/v1/index/getDanmuInfo?" + q, "https://live.bilibili.com/" + realRoom);
            var code = Json.Long(j, "code");
            if (code != 0)
            {
                var msg = Json.Str(j, "message") ?? Json.Str(j, "msg") ?? "";
                if (code == -352) throw new BiliException("B站风控拦截了连接（-352），建议扫码登录后再连接");
                throw new BiliException("未取得直播间连接凭证（" + code + " " + msg + "）");
            }
            var info = new DanmuInfo { Token = Json.Str(j, "data", "token") ?? "" };
            var list = Json.Get(j, "data", "host_list") as object[];
            if (list != null)
            {
                foreach (var h in list)
                {
                    var host = Json.Str(h, "host");
                    var port = Json.Long(h, "wss_port");
                    if (!string.IsNullOrEmpty(host)) info.Hosts.Add("wss://" + host + ":" + (port > 0 ? port : 443) + "/sub");
                }
            }
            if (info.Hosts.Count == 0) info.Hosts.Add("wss://broadcastlv.chat.bilibili.com:443/sub");
            return info;
        }

        // ---- QR login ----
        public void QrGenerate(out string url, out string key)
        {
            var j = Http.GetJson("https://passport.bilibili.com/x/passport-login/web/qrcode/generate?source=main-fe-header", "https://www.bilibili.com/");
            if (Json.Long(j, "code") != 0) throw new BiliException("获取登录二维码失败：" + (Json.Str(j, "message") ?? ""));
            url = Json.Str(j, "data", "url");
            key = Json.Str(j, "data", "qrcode_key");
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key)) throw new BiliException("获取登录二维码失败");
        }

        /// <summary>0 = success, 86101 = not scanned, 86090 = scanned not confirmed, 86038 = expired.</summary>
        public int QrPoll(string key)
        {
            var j = Http.GetJson("https://passport.bilibili.com/x/passport-login/web/qrcode/poll?source=main-fe-header&qrcode_key=" + Uri.EscapeDataString(key), "https://www.bilibili.com/");
            var code = (int)Json.Long(j, "data", "code");
            if (code == 0) Save();
            return code;
        }
    }

    public class Frame
    {
        public int Op;
        public int Ver;
        public byte[] Body;
    }

    public static class Packet
    {
        public const int OpHeartbeat = 2, OpHeartbeatReply = 3, OpMessage = 5, OpAuth = 7, OpAuthReply = 8;

        public static int BrotliSkipped;

        public static byte[] Make(int op, byte[] body)
        {
            int len = 16 + body.Length;
            var b = new byte[len];
            W32(b, 0, len); W16(b, 4, 16); W16(b, 6, 1); W32(b, 8, op); W32(b, 12, 1);
            Buffer.BlockCopy(body, 0, b, 16, body.Length);
            return b;
        }

        static void W32(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        static void W16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
        static int R32(byte[] b, int o) { return (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]; }
        static int R16(byte[] b, int o) { return (b[o] << 8) | b[o + 1]; }

        public static List<Frame> Parse(byte[] data)
        {
            var list = new List<Frame>();
            Parse(data, list, 0);
            return list;
        }

        static void Parse(byte[] data, List<Frame> list, int depth)
        {
            int off = 0;
            while (off + 16 <= data.Length)
            {
                int plen = R32(data, off), hlen = R16(data, off + 4), ver = R16(data, off + 6), op = R32(data, off + 8);
                if (plen < 16 || hlen < 16 || hlen > plen || off + plen > data.Length) throw new BiliException("直播消息长度无效");
                var body = new byte[plen - hlen];
                Buffer.BlockCopy(data, off + hlen, body, 0, body.Length);
                if (op == OpMessage && ver == 2 && depth < 2) Parse(Inflate(body), list, depth + 1);
                else if (op == OpMessage && ver == 3) Interlocked.Increment(ref BrotliSkipped); // 无法解压：跳过这一批，保持连接
                else list.Add(new Frame { Op = op, Ver = ver, Body = body });
                off += plen;
            }
        }

        public static byte[] Inflate(byte[] z)
        {
            if (z.Length < 2) throw new BiliException("压缩直播消息截断");
            using (var src = new MemoryStream(z, 2, z.Length - 2))
            using (var ds = new DeflateStream(src, CompressionMode.Decompress))
            using (var dst = new MemoryStream())
            {
                var buf = new byte[16384];
                int n;
                while ((n = ds.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    if (dst.Length > 32 * 1024 * 1024) throw new BiliException("解压消息过大");
                }
                return dst.ToArray();
            }
        }

        public static byte[] Deflate(byte[] raw)
        {
            using (var dst = new MemoryStream())
            {
                dst.WriteByte(0x78); dst.WriteByte(0x9C);
                using (var ds = new DeflateStream(dst, CompressionMode.Compress, true)) ds.Write(raw, 0, raw.Length);
                // Adler-32 (not checked by our reader, but keeps the stream valid)
                uint a = 1, b = 0;
                foreach (var x in raw) { a = (a + x) % 65521; b = (b + a) % 65521; }
                uint ad = (b << 16) | a;
                dst.WriteByte((byte)(ad >> 24)); dst.WriteByte((byte)(ad >> 16)); dst.WriteByte((byte)(ad >> 8)); dst.WriteByte((byte)ad);
                return dst.ToArray();
            }
        }
    }

    public class LiveEvent
    {
        public string Kind;      // danmaku | gift | sc | guard
        public long Uid;
        public string User = "";
        public string Text = "";
        public string Gift = "";
        public string AltGift = "";
        public string Tid = "";
        public int Num = 1;
    }

    /// <summary>Minimal protobuf reader (B站 SEND_GIFT_V2 carries its payload as base64 protobuf in data.pb).</summary>
    public class Proto
    {
        readonly Dictionary<int, List<object>> fields = new Dictionary<int, List<object>>();

        public Proto(byte[] b)
        {
            if (b == null) return;
            int i = 0;
            while (i < b.Length)
            {
                ulong key = Varint(b, ref i);
                int field = (int)(key >> 3), wt = (int)(key & 7);
                object v;
                switch (wt)
                {
                    case 0: v = Varint(b, ref i); break;
                    case 1: v = Slice(b, ref i, 8); break;
                    case 2:
                        ulong len = Varint(b, ref i);
                        if (len > (ulong)(b.Length - i)) throw new BiliException("protobuf长度无效");
                        v = Slice(b, ref i, (int)len); break;
                    case 5: v = Slice(b, ref i, 4); break;
                    default: throw new BiliException("protobuf格式不支持");
                }
                List<object> l;
                if (!fields.TryGetValue(field, out l)) fields[field] = l = new List<object>();
                l.Add(v);
            }
        }

        static byte[] Slice(byte[] b, ref int i, int n)
        {
            if (n < 0 || i + n > b.Length) throw new BiliException("protobuf截断");
            var r = new byte[n];
            Buffer.BlockCopy(b, i, r, 0, n);
            i += n;
            return r;
        }

        public static ulong Varint(byte[] b, ref int i)
        {
            ulong r = 0;
            for (int shift = 0; ; shift += 7)
            {
                if (i >= b.Length) throw new BiliException("protobuf截断");
                if (shift > 63) throw new BiliException("protobuf整数溢出");
                byte x = b[i++];
                r |= (ulong)(x & 0x7f) << shift;
                if ((x & 0x80) == 0) return r;
            }
        }

        public byte[] Bytes(int n)
        {
            List<object> l;
            if (fields.TryGetValue(n, out l)) foreach (var o in l) { var b = o as byte[]; if (b != null) return b; }
            return null;
        }

        public string Text(int n) { var b = Bytes(n); return b == null ? "" : Encoding.UTF8.GetString(b); }

        public long Num(int n)
        {
            List<object> l;
            if (fields.TryGetValue(n, out l)) foreach (var o in l) if (o is ulong) return (long)(ulong)o;
            return 0;
        }

        public IEnumerable<byte[]> Repeated(int n)
        {
            List<object> l;
            if (fields.TryGetValue(n, out l)) foreach (var o in l) { var b = o as byte[]; if (b != null) yield return b; }
        }

        // --- tiny writer, used by the self-test to build sample messages ---
        public static void WriteVarint(List<byte> o, ulong v) { while (v >= 0x80) { o.Add((byte)(v | 0x80)); v >>= 7; } o.Add((byte)v); }
        public static void WriteNum(List<byte> o, int field, ulong v) { WriteVarint(o, (ulong)(field << 3)); WriteVarint(o, v); }
        public static void WriteBytes(List<byte> o, int field, byte[] v) { WriteVarint(o, (ulong)((field << 3) | 2)); WriteVarint(o, (ulong)v.Length); o.AddRange(v); }
        public static void WriteText(List<byte> o, int field, string v) { WriteBytes(o, field, Encoding.UTF8.GetBytes(v)); }
    }

    public static class LiveParser
    {
        /// <summary>
        /// 统一弹幕文字：全角转半角（NFKC）、去掉零宽/控制字符、常见繁体字转简体，方便和关键词比对。
        /// </summary>
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { s = s.Normalize(NormalizationForm.FormKC); } catch { }
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                var cat = char.GetUnicodeCategory(ch);
                if (cat == System.Globalization.UnicodeCategory.Format || (char.IsControl(ch) && ch != '\n')) continue;
                int i = Trad.IndexOf(ch);
                sb.Append(i >= 0 ? Simp[i] : ch);
            }
            return sb.ToString().Trim();
        }

        /// <summary>Same as Normalize (without trimming), char by char, and records which original index each output char came from.</summary>
        public static string NormalizeWithMap(string s, out int[] map)
        {
            s = s ?? "";
            var sb = new StringBuilder(s.Length);
            var m = new List<int>(s.Length + 1);
            for (int i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                var cat = char.GetUnicodeCategory(ch);
                if (cat == System.Globalization.UnicodeCategory.Format || (char.IsControl(ch) && ch != '\n')) continue;
                string one = ch.ToString();
                if (!char.IsSurrogate(ch)) { try { one = one.Normalize(NormalizationForm.FormKC); } catch { } }
                foreach (var c in one)
                {
                    int t = Trad.IndexOf(c);
                    sb.Append(t >= 0 ? Simp[t] : c);
                    m.Add(i);
                }
            }
            m.Add(s.Length);
            map = m.ToArray();
            return sb.ToString();
        }

        const string Trad = "話險書隨機張題號個頁條問運選擇氣禮與這們為麼會說愛開搖點擲";
        const string Simp = "话险书随机张题号个页条问运选择气礼与这们为么会说爱开摇点掷";

        public static string Cmd(string json)
        {
            try { return (Json.Str(Json.Parse(json), "cmd") ?? "").Split(':')[0]; } catch { return "?"; }
        }

        /// <summary>One live message may carry several gifts (SEND_GIFT_V2).</summary>
        public static List<LiveEvent> ParseAll(string json)
        {
            var list = new List<LiveEvent>();
            var j = Json.Parse(json);
            var cmd = (Json.Str(j, "cmd") ?? "").Split(':')[0];
            if (cmd == "SEND_GIFT_V2")
            {
                var pb = Json.Str(j, "data", "pb");
                if (string.IsNullOrEmpty(pb)) return list;
                var m = new Proto(Convert.FromBase64String(pb));
                var user = new Proto(m.Bytes(9));
                long uid = m.Num(1);
                string uname = user.Text(3);
                foreach (var raw in m.Repeated(10))
                {
                    var it = new Proto(raw);
                    var name = it.Text(2);
                    if (name.Length == 0) continue;
                    var alt = it.Text(8);
                    list.Add(new LiveEvent
                    {
                        Kind = "gift", Uid = uid, User = uname, Gift = name, Text = name,
                        AltGift = alt.Length > 0 && alt.Length < 40 ? alt : "",
                        Num = (int)Math.Max(1, Math.Min(int.MaxValue, it.Num(3))),
                        Tid = it.Text(9)
                    });
                }
                return list;
            }
            var one = Parse(j, cmd);
            if (one != null) list.Add(one);
            return list;
        }

        public static LiveEvent Parse(string json)
        {
            var l = ParseAll(json);
            return l.Count > 0 ? l[0] : null;
        }

        static LiveEvent Parse(object j, string cmd)
        {
            if (cmd.StartsWith("DANMU_MSG", StringComparison.Ordinal))
            {
                var e = new LiveEvent { Kind = "danmaku" };
                e.Text = Json.Str(j, "info", 1) ?? "";
                e.Uid = Json.Long(j, "info", 2, 0);
                var n1 = Json.Str(j, "info", 0, 15, "user", "base", "name");
                var n2 = Json.Str(j, "info", 2, 1);
                e.User = !string.IsNullOrEmpty(n1) ? n1 : (n2 ?? "");
                return e;
            }
            if (cmd == "SEND_GIFT")
            {
                var e = new LiveEvent { Kind = "gift" };
                e.Uid = Json.Long(j, "data", "uid");
                e.User = Json.Str(j, "data", "uname") ?? "";
                var orig = Json.Str(j, "data", "blind_gift", "original_gift_name");
                e.Gift = !string.IsNullOrEmpty(orig) ? orig : (Json.Str(j, "data", "giftName") ?? "");
                e.Text = Json.Str(j, "data", "giftName") ?? "";
                e.Num = (int)Math.Max(1, Json.Long(j, "data", "num"));
                e.Tid = Json.Str(j, "data", "tid") ?? "";
                return e;
            }
            if (cmd == "SUPER_CHAT_MESSAGE")
            {
                var e = new LiveEvent { Kind = "sc" };
                e.Uid = Json.Long(j, "data", "uid");
                e.User = Json.Str(j, "data", "user_info", "uname") ?? "";
                e.Text = Json.Str(j, "data", "message") ?? "";
                return e;
            }
            if (cmd == "GUARD_BUY")
            {
                var e = new LiveEvent { Kind = "guard" };
                e.Uid = Json.Long(j, "data", "uid");
                e.User = Json.Str(j, "data", "username") ?? "";
                e.Gift = Json.Str(j, "data", "gift_name") ?? "舰长";
                e.Num = (int)Math.Max(1, Json.Long(j, "data", "num"));
                return e;
            }
            return null;
        }
    }

    /// <summary>Connects to a live room's danmaku stream and reconnects automatically.</summary>
    public class LiveClient
    {
        public event Action<string, bool> Status;   // text, connected
        public event Action<LiveEvent> Event;
        public event Action<string> Log;

        readonly BiliSession session;
        CancellationTokenSource cts;
        readonly object gate = new object();

        public LiveClient(BiliSession s) { session = s; }

        public bool Running { get { lock (gate) return cts != null; } }

        public void Start(long room)
        {
            Stop();
            var c = new CancellationTokenSource();
            lock (gate) cts = c;
            Task.Run(() => Run(room, c.Token));
        }

        public void Stop()
        {
            CancellationTokenSource c;
            lock (gate) { c = cts; cts = null; }
            if (c != null) { try { c.Cancel(); } catch { } }
        }

        readonly LinkedList<string> history = new LinkedList<string>();

        void Remember(string s)
        {
            lock (history)
            {
                history.AddLast(DateTime.Now.ToString("HH:mm:ss") + " " + s);
                while (history.Count > 80) history.RemoveFirst();
            }
        }

        public string History()
        {
            lock (history) return string.Join(Environment.NewLine, history);
        }

        // ---- message statistics & gift de-duplication (B站 may send the same gift as SEND_GIFT and SEND_GIFT_V2) ----
        readonly Dictionary<string, int> cmdCounts = new Dictionary<string, int>();
        readonly LinkedList<string> recentGifts = new LinkedList<string>();
        readonly Dictionary<string, DateTime> seenGift = new Dictionary<string, DateTime>();

        void Count(string cmd)
        {
            lock (cmdCounts) { int n; cmdCounts.TryGetValue(cmd, out n); cmdCounts[cmd] = n + 1; }
        }

        readonly LinkedList<string> recentDanmaku = new LinkedList<string>();

        void NoteDanmaku(LiveEvent ev)
        {
            var t = ev.Text ?? "";
            var codes = new StringBuilder();
            foreach (var ch in t) if (ch < 0x20 || (ch >= 0x2000 && ch <= 0x206F) || ch == 0xFEFF || ch >= 0xE000 && ch <= 0xF8FF) codes.Append(" U+" + ((int)ch).ToString("X4"));
            lock (recentDanmaku)
            {
                recentDanmaku.AddLast(DateTime.Now.ToString("HH:mm:ss") + " " + ev.User + "：" + t + (codes.Length > 0 ? "  [特殊字符" + codes + "]" : ""));
                while (recentDanmaku.Count > 20) recentDanmaku.RemoveFirst();
            }
        }

        void NoteGift(LiveEvent ev)
        {
            lock (recentGifts)
            {
                recentGifts.AddLast(DateTime.Now.ToString("HH:mm:ss") + " " + ev.User + " 送出「" + ev.Gift + "」×" + ev.Num + (ev.AltGift.Length > 0 ? "（" + ev.AltGift + "）" : ""));
                while (recentGifts.Count > 20) recentGifts.RemoveFirst();
            }
        }

        public bool Duplicate(LiveEvent ev)
        {
            var now = DateTime.UtcNow;
            string key = ev.Tid.Length > 0 && ev.Tid != "0" ? "t" + ev.Tid : "g" + ev.Uid + "|" + ev.Gift + "|" + ev.Num;
            double window = key[0] == 't' ? 600 : 1.5;
            lock (seenGift)
            {
                if (seenGift.Count > 2000)
                {
                    var old = seenGift.Where(kv => (now - kv.Value).TotalSeconds > 600).Select(kv => kv.Key).ToList();
                    foreach (var k in old) seenGift.Remove(k);
                }
                DateTime t;
                if (seenGift.TryGetValue(key, out t) && (now - t).TotalSeconds < window) return true;
                seenGift[key] = now;
                return false;
            }
        }

        public string Stats()
        {
            var sb = new StringBuilder();
            lock (cmdCounts)
            {
                if (cmdCounts.Count == 0) sb.AppendLine("（还没有收到直播消息）");
                else sb.AppendLine(string.Join("，", cmdCounts.OrderByDescending(kv => kv.Value).Take(30).Select(kv => kv.Key + "×" + kv.Value)));
            }
            if (Packet.BrotliSkipped > 0) sb.AppendLine("无法解压而跳过的消息批次：" + Packet.BrotliSkipped);
            sb.AppendLine("-- 最近收到的弹幕 --");
            lock (recentDanmaku) sb.AppendLine(recentDanmaku.Count == 0 ? "（暂无）" : string.Join(Environment.NewLine, recentDanmaku));
            sb.AppendLine("-- 最近收到的礼物 --");
            lock (recentGifts) sb.Append(recentGifts.Count == 0 ? "（暂无）" : string.Join(Environment.NewLine, recentGifts));
            return sb.ToString();
        }

        void Say(string s, bool ok) { Remember("[状态] " + s); var h = Status; if (h != null) h(s, ok); }
        void L(string s) { Remember("[记录] " + s); var h = Log; if (h != null) h(s); }

        async Task Run(long room, CancellationToken ct)
        {
            int attempt = 0;
            while (!ct.IsCancellationRequested)
            {
                bool authed = false;
                try
                {
                    Say("正在读取直播间信息…（网络：" + NetMode.Label() + "）", false);
                    session.EnsureBuvid();
                    var info = session.RefreshNav();
                    if (session.HasLoginCookie && !info.LoggedIn) L("登录已失效，请重新扫码登录（本次以未登录方式连接）");
                    var real = session.ResolveRoom(room);
                    Say("正在获取直播间连接权限…", false);
                    var dm = session.GetDanmuInfo(real);
                    var host = dm.Hosts[attempt % dm.Hosts.Count];
                    Say("正在连接直播消息…", false);
                    await RunSocket(host, real, info.LoggedIn ? info.Mid : 0, dm.Token, session.Http.Cookie("buvid3") ?? "", ct, () =>
                    {
                        authed = true;
                        attempt = 0;
                        Say("已连接 · 房间 " + real + (info.LoggedIn ? " · 已登录" : " · 未登录（名字会打码）") + " · " + NetMode.Label(), true);
                    });
                    if (!ct.IsCancellationRequested) L("直播消息连接已关闭，准备重连");
                }
                catch (OperationCanceledException) { if (ct.IsCancellationRequested) break; L("连接超时，正在重连…"); }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    L("连接失败：" + Describe(ex));
                    CrashLog.Write("直播连接", ex);
                }
                if (ct.IsCancellationRequested) break;
                attempt++;
                if (!authed && NetMode.Mode == "auto")
                {
                    NetMode.AutoUseProxy = !NetMode.AutoUseProxy;
                    L("自动模式：下次改用" + (NetMode.AutoUseProxy ? "系统代理" : "直连") + "重试");
                }
                int wait = authed ? 2 : Math.Min(30, 2 << Math.Min(attempt, 4));
                Say("连接中断 · " + wait + " 秒后自动重连", false);
                try { await Task.Delay(wait * 1000, ct); } catch { break; }
            }
            Say("未连接", false);
        }

        public static string Describe(Exception ex)
        {
            if (ex is BiliException) return ex.Message;
            if (ex is NotSupportedException && ex.Message == "brotli") return "服务器未采用兼容压缩协议";
            var we = ex as WebException;
            if (we != null)
            {
                if (we.Status == WebExceptionStatus.Timeout) return "网络请求超时";
                if (we.Status == WebExceptionStatus.NameResolutionFailure) return "无法解析B站域名，请检查网络";
                return "网络请求失败（" + we.Status + "）";
            }
            if (ex is WebSocketException) return "实时连接失败（" + ex.Message + "）";
            if (ex is AggregateException && ex.InnerException != null) return Describe(ex.InnerException);
            return ex.GetType().Name + "：" + ex.Message;
        }

        public Task TestSocket(string url, long room, CancellationToken ct, Action onAuth)
        {
            return RunSocket(url, room, 0, "test-token", "TEST-BUVID", ct, onAuth);
        }

        async Task RunSocket(string url, long room, long uid, string token, string buvid, CancellationToken ct, Action onAuth)
        {
            using (var ws = new ClientWebSocket())
            using (var life = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                try { ws.Options.SetRequestHeader("Origin", "https://live.bilibili.com"); } catch { }
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);
                ws.Options.Proxy = NetMode.Proxy();
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    connectCts.CancelAfter(15000);
                    await ws.ConnectAsync(new Uri(url), connectCts.Token);
                }
                var sendLock = new SemaphoreSlim(1, 1);
                Func<byte[], Task> send = async bytes =>
                {
                    await sendLock.WaitAsync(life.Token);
                    try { await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Binary, true, life.Token); }
                    finally { sendLock.Release(); }
                };
                var auth = new Dictionary<string, object> {
                    { "uid", uid }, { "roomid", room }, { "protover", 2 }, { "buvid", buvid },
                    { "platform", "web" }, { "type", 2 }, { "key", token } };
                await send(Packet.Make(Packet.OpAuth, Encoding.UTF8.GetBytes(Json.Write(auth))));

                bool authed = false;
                DateTime lastData = DateTime.UtcNow;
                var started = DateTime.UtcNow;
                var heart = Task.Run(async () =>
                {
                    var hb = Packet.Make(Packet.OpHeartbeat, Encoding.UTF8.GetBytes("[object Object]"));
                    var lastBeat = DateTime.UtcNow;
                    while (!life.IsCancellationRequested)
                    {
                        try { await Task.Delay(1000, life.Token); } catch { return; }
                        var now = DateTime.UtcNow;
                        if (!authed && now - started > TimeSpan.FromSeconds(12)) { L("直播间认证超时"); life.Cancel(); return; }
                        if (now - lastData > TimeSpan.FromSeconds(75)) { L("长时间没有收到服务器消息"); life.Cancel(); return; }
                        if (authed && now - lastBeat >= TimeSpan.FromSeconds(30))
                        {
                            lastBeat = now;
                            try { await send(hb); } catch { life.Cancel(); return; }
                        }
                    }
                });

                var buf = new byte[65536];
                var ms = new MemoryStream();
                try
                {
                    while (ws.State == WebSocketState.Open && !life.IsCancellationRequested)
                    {
                        var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), life.Token);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        ms.Write(buf, 0, r.Count);
                        if (ms.Length > 16 * 1024 * 1024) throw new BiliException("直播消息超过大小限制");
                        if (!r.EndOfMessage) continue;
                        var data = ms.ToArray();
                        ms.SetLength(0);
                        lastData = DateTime.UtcNow;
                        List<Frame> frames;
                        try { frames = Packet.Parse(data); }
                        catch (Exception ex) { L("收到无法解析的直播消息，已跳过（" + ex.Message + "）"); continue; }
                        foreach (var f in frames)
                        {
                            if (f.Op == Packet.OpAuthReply)
                            {
                                var j = Json.Parse(Encoding.UTF8.GetString(f.Body));
                                if (Json.Long(j, "code") != 0) throw new BiliException("直播间认证被拒绝（" + Json.Long(j, "code") + "），请稍后重新连接");
                                authed = true;
                                await send(Packet.Make(Packet.OpHeartbeat, Encoding.UTF8.GetBytes("[object Object]")));
                                onAuth();
                            }
                            else if (f.Op == Packet.OpMessage)
                            {
                                try
                                {
                                    var text = Encoding.UTF8.GetString(f.Body);
                                    Count(LiveParser.Cmd(text));
                                    foreach (var ev in LiveParser.ParseAll(text))
                                    {
                                        if (ev.Kind == "danmaku") NoteDanmaku(ev);
                                        if (ev.Kind == "gift")
                                        {
                                            NoteGift(ev);
                                            if (Duplicate(ev)) continue;
                                        }
                                        var h = Event; if (h != null) h(ev);
                                    }
                                }
                                catch (Exception ex) { CrashLog.Write("处理直播消息", ex); }
                            }
                        }
                    }
                }
                finally
                {
                    life.Cancel();
                    try { if (ws.State == WebSocketState.Open) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
                    try { await heart; } catch { }
                }
            }
        }
    }
}
