using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DiceDare
{
    public static class AppInfo
    {
        public const string Version = "1.0";
        public const string Title = "摇骰子大冒险 · 直播版";
    }

    public static class Paths
    {
        static string dir;
        public static string Dir
        {
            get
            {
                if (dir != null) return dir;
                var exeDir = AppDomain.CurrentDomain.BaseDirectory;
                try
                {
                    var test = Path.Combine(exeDir, ".write-test");
                    File.WriteAllText(test, "ok");
                    File.Delete(test);
                    dir = exeDir;
                }
                catch
                {
                    dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiceDareLive");
                    Directory.CreateDirectory(dir);
                }
                return dir;
            }
        }
        public static string Settings { get { return Path.Combine(Dir, "settings.json"); } }
        public static string Dice { get { return Path.Combine(Dir, "dice.txt"); } }
        public static string Login { get { return Path.Combine(Dir, "bili-login.dat"); } }
        public static string ErrorLog { get { return Path.Combine(Dir, "error.log"); } }
    }

    public static class CrashLog
    {
        static readonly object gate = new object();
        static readonly Regex Secret = new Regex(@"(?i)(SESSDATA|bili_jct|qrcode_key|token|key)(\s*[=:""]+\s*)[^\s;&""',}]+");

        public static string Redact(string s) { return Secret.Replace(s ?? "", "$1$2[redacted]"); }

        public static void Write(string where, Exception ex)
        {
            Write(where + "：" + ex);
        }

        public static void Write(string line)
        {
            try
            {
                lock (gate)
                {
                    var f = Paths.ErrorLog;
                    if (File.Exists(f) && new FileInfo(f).Length > 2 * 1024 * 1024) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + AppInfo.Version + " | " + Redact(line) + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    public class Settings
    {
        public string Room = "";
        public string GiftNames = "人气票";
        public string RollKeywords = "";
        public int UserCooldown = 60;
        public int DisplaySeconds = 25;
        public int MaxQueue = 20;
        public bool GuardTriggers = false;
        public bool SuperChatTriggers = true;
        public bool ShowUserName = true;
        public bool IdleDice = true;
        public string IdleHint = "";
        public string Blocklist = "";
        public bool ShowDanmaku = true;
        public int Port = 0;
        public string NetworkMode = "auto";
        public bool AutoConnect = true;
        public bool OverlayVisible = true;
        public bool OverlayLocked = false;
        public int OverlayX = -1;
        public int OverlayY = -1;
        public double OverlayScale = 0.6;

        public static Settings Load()
        {
            try
            {
                if (File.Exists(Paths.Settings))
                {
                    var s = Json.To<Settings>(File.ReadAllText(Paths.Settings, Encoding.UTF8));
                    if (s != null) { s.Normalize(); return s; }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("读取设置", ex);
                try { File.Copy(Paths.Settings, Paths.Settings + ".bad", true); } catch { }
            }
            var d = new Settings();
            d.Normalize();
            return d;
        }

        public void Normalize()
        {
            Room = Room ?? ""; GiftNames = GiftNames ?? ""; RollKeywords = RollKeywords ?? ""; IdleHint = IdleHint ?? ""; Blocklist = Blocklist ?? "";
            if (NetworkMode != "direct" && NetworkMode != "system") NetworkMode = "auto";
            if (double.IsNaN(OverlayScale) || OverlayScale < 0.3 || OverlayScale > 2.0) OverlayScale = 0.6;
            UserCooldown = Clamp(UserCooldown, 0, 3600);
            DisplaySeconds = Clamp(DisplaySeconds, 8, 600);
            MaxQueue = Clamp(MaxQueue, 1, 200);
        }

        static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }

        public void Save()
        {
            Normalize();
            var tmp = Paths.Settings + ".tmp";
            File.WriteAllText(tmp, Json.Write(this), new UTF8Encoding(false));
            if (File.Exists(Paths.Settings)) File.Replace(tmp, Paths.Settings, null);
            else File.Move(tmp, Paths.Settings);
        }

        public static List<string> SplitList(string s)
        {
            return (s ?? "").Split(new[] { ',', '，', '、', ';', '；', '\n', '\r', '|' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
        }

        public string AutoHint()
        {
            if (IdleHint.Trim().Length > 0) return IdleHint.Trim();
            var parts = new List<string>();
            var g = SplitList(GiftNames);
            if (g.Contains("*")) parts.Add("送任意礼物");
            else if (g.Count > 0) parts.Add("送「" + string.Join("/", g.Take(3)) + "」");
            var k = SplitList(RollKeywords);
            if (k.Count > 0) parts.Add("弹幕发「" + k[0] + "」");
            if (parts.Count == 0) return "摇骰子大冒险，点数越大挑战越大";
            return string.Join(" 或 ", parts) + "摇骰子，点数决定主播的大冒险";
        }
    }

    public class Tier
    {
        public string Name = "";
        public List<string> Dares = new List<string>();
    }

    public static class DiceBook
    {
        public static readonly string[] DefaultNames = { "小试牛刀", "有点意思", "渐入佳境", "认真挑战", "高能预警", "终极大冒险" };

        public static string Embedded(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream(name))
            {
                if (s == null) throw new FileNotFoundException("内置素材缺失：" + name);
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        static readonly Regex Header = new Regex(@"^[【\[]\s*(?<n>[1-6１-６])\s*[点點]?\s*(?:[·・:：\-—]\s*(?<name>[^】\]]*))?[】\]]");

        /// <summary>Parses 【N点 · 名字】 sections. Always returns 6 tiers (index 0 = 1 点).</summary>
        public static Tier[] Parse(string text)
        {
            var tiers = new Tier[6];
            for (int i = 0; i < 6; i++) tiers[i] = new Tier { Name = DefaultNames[i] };
            int cur = -1;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var m = Header.Match(line);
                if (m.Success)
                {
                    var n = m.Groups["n"].Value;
                    cur = (n[0] >= '１' ? n[0] - '１' : n[0] - '1');
                    var name = m.Groups["name"].Success ? m.Groups["name"].Value.Trim() : "";
                    if (name.Length > 0) tiers[cur].Name = name.Length > 10 ? name.Substring(0, 10) : name;
                    continue;
                }
                if (cur < 0) continue;
                var d = line.Length > 80 ? line.Substring(0, 80) : line;
                if (!tiers[cur].Dares.Contains(d)) tiers[cur].Dares.Add(d);
            }
            return tiers;
        }

        public static Tier[] Load(out string note)
        {
            note = "";
            try
            {
                if (!File.Exists(Paths.Dice)) File.WriteAllText(Paths.Dice, Embedded("dice.txt"), new UTF8Encoding(true));
                var t = Parse(File.ReadAllText(Paths.Dice, Encoding.UTF8));
                var empty = Enumerable.Range(0, 6).Where(i => t[i].Dares.Count == 0).Select(i => (i + 1) + "点").ToList();
                if (empty.Count < 6)
                {
                    if (empty.Count > 0) note = "提醒：" + string.Join("、", empty) + " 没有题目，摇到时会从其他档里抽";
                    return t;
                }
                note = "dice.txt 里没有题目，已使用内置题库";
            }
            catch (Exception ex)
            {
                note = "读取题库失败，已使用内置题库";
                CrashLog.Write("读取题库", ex);
            }
            return Parse(Embedded("dice.txt"));
        }
    }

    public class Roll
    {
        public long Id;
        public string Source = "";     // 礼物 / 弹幕 / SC / 舰长 / 测试
        public string Gift = "";
        public long Uid;
        public string User = "";
        public int RequestedFace;      // 0 = 随机
        public int Face;
        public string Tier = "";
        public string Text = "";
        public DateTime Queued;
    }

    /// <summary>Dice queue, cooldowns and dare selection. Thread-safe; time passed in for testability.</summary>
    public class DiceEngine
    {
        readonly object gate = new object();
        readonly Queue<Roll> queue = new Queue<Roll>();
        readonly Dictionary<string, DateTime> lastAsk = new Dictionary<string, DateTime>();
        readonly LinkedList<string>[] recent = Enumerable.Range(0, 6).Select(_ => new LinkedList<string>()).ToArray();
        readonly Func<int, int> rng;
        Tier[] tiers = DiceBook.Parse("【1点】\n对镜头笑一个");
        Roll current;
        DateTime currentStart, nextAllowed = DateTime.MinValue;
        long nextId;
        public Settings Settings;
        public event Action<Roll> Started;

        public const int GapMs = 800;

        public DiceEngine(Settings s, Func<int, int> random = null)
        {
            Settings = s;
            rng = random ?? SecureIndex;
        }

        public static int SecureIndex(int n)
        {
            if (n <= 1) return 0;
            var b = new byte[4];
            using (var r = RandomNumberGenerator.Create())
            {
                uint lim = (uint)(uint.MaxValue - (uint.MaxValue % (uint)n));
                uint v;
                do { r.GetBytes(b); v = BitConverter.ToUInt32(b, 0); } while (v >= lim);
                return (int)(v % (uint)n);
            }
        }

        public void SetTiers(Tier[] t)
        {
            if (t == null || t.Length != 6 || t.All(x => x.Dares.Count == 0)) return;
            lock (gate) { tiers = t; foreach (var r in recent) r.Clear(); }
        }

        public Tier[] Tiers { get { lock (gate) return tiers; } }
        public int TotalDares { get { lock (gate) return tiers.Sum(t => t.Dares.Count); } }
        public int QueueCount { get { lock (gate) return queue.Count; } }
        public Roll Current { get { lock (gate) return current; } }

        static readonly char[] Junk = { ' ', '\t', ':', '：', ',', '，', '、', '!', '！', '。', '.', '~', '～', '?', '？', '-', '—', '…', '♡', '❤', '　' };

        /// <summary>True when a danmaku asks to roll (keyword at the start, nothing but punctuation after it).</summary>
        public bool Match(string text)
        {
            var t = LiveParser.Normalize(text ?? "");
            foreach (var k0 in Settings.SplitList(Settings.RollKeywords))
            {
                var k = LiveParser.Normalize(k0);
                if (k.Length == 0) continue;
                if (t.StartsWith(k, StringComparison.OrdinalIgnoreCase) && t.Substring(k.Length).Trim(Junk).Length == 0) return true;
            }
            return false;
        }

        public bool GiftMatches(params string[] names)
        {
            var g = Settings.SplitList(Settings.GiftNames);
            if (g.Count == 0) return false;
            if (g.Contains("*")) return true;
            return names.Any(n => !string.IsNullOrEmpty(n) && g.Any(x => string.Equals(x, n.Trim(), StringComparison.OrdinalIgnoreCase)));
        }

        string Blocked(string s)
        {
            foreach (var w in Settings.SplitList(Settings.Blocklist))
                if (s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return w;
            return null;
        }

        public string Submit(string source, long uid, string user, string gift, int face, DateTime now, bool bypassCooldown)
        {
            user = string.IsNullOrWhiteSpace(user) ? "神秘观众" : user.Trim();
            if (Blocked(user) != null) return "名字含屏蔽词，已忽略";
            lock (gate)
            {
                var key = uid > 0 ? "u" + uid : "n" + user;
                DateTime last;
                if (!bypassCooldown && Settings.UserCooldown > 0 && lastAsk.TryGetValue(key, out last) && (now - last).TotalSeconds < Settings.UserCooldown)
                    return "冷却中（还需 " + Math.Ceiling(Settings.UserCooldown - (now - last).TotalSeconds) + " 秒）";
                if (queue.Count >= Settings.MaxQueue) return "排队已满，已忽略";
                lastAsk[key] = now;
                if (lastAsk.Count > 5000) lastAsk.Clear();
                var r = new Roll { Id = ++nextId, Source = source, Gift = gift ?? "", Uid = uid, User = user, RequestedFace = face >= 1 && face <= 6 ? face : 0, Queued = now };
                queue.Enqueue(r);
                Tick(now);
                return current == r ? "开始摇骰子" : "已排队（前面 " + (queue.Count - 1 + (current != null ? 1 : 0)) + " 位）";
            }
        }

        string PickDare(int face)
        {
            int ti = face - 1;
            var list = tiers[ti].Dares;
            if (list.Count == 0)
            {
                // 这一档没写题目：找最近的有题目的一档
                for (int d = 1; d < 6 && list.Count == 0; d++)
                {
                    if (ti - d >= 0 && tiers[ti - d].Dares.Count > 0) { list = tiers[ti - d].Dares; break; }
                    if (ti + d < 6 && tiers[ti + d].Dares.Count > 0) { list = tiers[ti + d].Dares; break; }
                }
            }
            var rec = recent[ti];
            int avoid = Math.Min(list.Count / 2, 10);
            var pick = list[rng(list.Count)];
            for (int tries = 0; tries < 10 && rec.Contains(pick); tries++) pick = list[rng(list.Count)];
            rec.AddLast(pick);
            while (rec.Count > avoid) rec.RemoveFirst();
            return pick;
        }

        public void Tick(DateTime now)
        {
            Roll started = null;
            lock (gate)
            {
                if (current != null && (now - currentStart).TotalMilliseconds >= Settings.DisplaySeconds * 1000)
                {
                    current = null;
                    nextAllowed = now.AddMilliseconds(GapMs);
                }
                if (current == null && queue.Count > 0 && now >= nextAllowed)
                {
                    var r = queue.Dequeue();
                    r.Face = r.RequestedFace > 0 ? r.RequestedFace : rng(6) + 1;
                    r.Tier = tiers[r.Face - 1].Name;
                    r.Text = PickDare(r.Face);
                    current = r;
                    currentStart = now;
                    started = r;
                }
            }
            if (started != null) { var h = Started; if (h != null) h(started); }
        }

        public void Skip(DateTime now)
        {
            lock (gate) { if (current != null) { current = null; nextAllowed = now.AddMilliseconds(GapMs); } }
            Tick(now);
        }

        public void ClearQueue() { lock (gate) queue.Clear(); }

        public Dictionary<string, object> State(DateTime now)
        {
            Tick(now);
            lock (gate)
            {
                var s = Settings;
                var d = new Dictionary<string, object>();
                d["active"] = current != null;
                d["queue"] = queue.Count;
                d["idleDice"] = s.IdleDice;
                d["hint"] = s.AutoHint();
                d["duration"] = s.DisplaySeconds * 1000;
                if (current != null)
                {
                    d["id"] = current.Id;
                    d["elapsed"] = (long)(now - currentStart).TotalMilliseconds;
                    d["user"] = s.ShowUserName ? current.User : "";
                    d["face"] = current.Face;
                    d["tier"] = current.Tier;
                    d["text"] = current.Text;
                    d["source"] = current.Source;
                    d["gift"] = current.Gift;
                }
                return d;
            }
        }
    }

    /// <summary>Tiny loopback-only HTTP server for the OBS browser source.</summary>
    public class LocalServer
    {
        TcpListener listener;
        public int Port { get; private set; }
        readonly Func<string> state;
        readonly byte[] page;
        volatile bool running;

        public LocalServer(Func<string> stateJson)
        {
            state = stateJson;
            page = Encoding.UTF8.GetBytes(DiceBook.Embedded("overlay.html"));
        }

        public string Url { get { return "http://127.0.0.1:" + Port + "/"; } }

        public void Start(int preferred)
        {
            var ports = new List<int>();
            if (preferred > 1024 && preferred < 65536) ports.Add(preferred);
            for (int p = 17950; p < 17970; p++) if (!ports.Contains(p)) ports.Add(p);
            foreach (var p in ports)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    listener = l; Port = p; running = true;
                    var t = new Thread(Loop) { IsBackground = true, Name = "overlay-http" };
                    t.Start();
                    return;
                }
                catch (SocketException) { }
            }
            throw new Exception("本地端口17950～17969均被占用，请关闭其他实例后重试。");
        }

        public void Stop() { running = false; try { listener.Stop(); } catch { } }

        void Loop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (!running) return; continue; }
                ThreadPool.QueueUserWorkItem(_ => Serve(c));
            }
        }

        void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 5000; c.SendTimeout = 5000;
                    var ns = c.GetStream();
                    var buf = new byte[8192];
                    int total = 0;
                    while (total < buf.Length)
                    {
                        int n = ns.Read(buf, total, buf.Length - total);
                        if (n <= 0) break;
                        total += n;
                        if (Encoding.ASCII.GetString(buf, 0, total).Contains("\r\n\r\n")) break;
                    }
                    var head = Encoding.ASCII.GetString(buf, 0, total);
                    var first = head.Split(new[] { "\r\n" }, StringSplitOptions.None)[0].Split(' ');
                    if (first.Length < 2) return;
                    var path = first[1];
                    int qi = path.IndexOf('?');
                    if (qi >= 0) path = path.Substring(0, qi);
                    if (first[0] != "GET") { Write(ns, "405 Method Not Allowed", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("GET only")); return; }
                    if (path == "/" || path == "/overlay.html") Write(ns, "200 OK", "text/html; charset=utf-8", page);
                    else if (path == "/state") Write(ns, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(state()));
                    else if (path == "/fonts.css") Write(ns, "200 OK", "text/css; charset=utf-8", Asset("fonts.css"), true);
                    else if (path == "/fonts/zcool.ttf")
                    {
                        var data = Asset("zcool.ttf");
                        if (data != null) Write(ns, "200 OK", "font/ttf", data, true);
                        else Write(ns, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not found"));
                    }
                    else Write(ns, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not found"));
                }
            }
            catch { }
        }

        static readonly Dictionary<string, byte[]> assets = new Dictionary<string, byte[]>();

        static byte[] Asset(string name)
        {
            lock (assets)
            {
                byte[] b;
                if (assets.TryGetValue(name, out b)) return b;
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    if (st == null) return null;
                    var ms = new MemoryStream();
                    st.CopyTo(ms);
                    b = ms.ToArray();
                }
                assets[name] = b;
                return b;
            }
        }

        static void Write(Stream s, string status, string type, byte[] body, bool cache = false)
        {
            var h = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                    "\r\nCache-Control: " + (cache ? "max-age=86400" : "no-store") + "\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(h);
            s.Write(hb, 0, hb.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }
    }
}
