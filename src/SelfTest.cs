using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace DiceDare
{
    public static class SelfTest
    {
        static int fails;
        static StringBuilder log = new StringBuilder();

        static void Check(string name, bool ok, string detail = "")
        {
            var line = (ok ? "PASS " : "FAIL ") + name + (ok || detail.Length == 0 ? "" : " :: " + detail);
            log.AppendLine(line);
            Console.WriteLine(line);
            if (!ok) fails++;
        }

        public static int Run(string[] args)
        {
            if (args.Length > 2 && args[1] == "--render") return Render(args[2]);
            try { Body(args); }
            catch (Exception ex) { Check("unexpected exception", false, ex.ToString()); }
            Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
            try { File.WriteAllText(Path.Combine(Paths.Dir, "self-test-result.txt"), log.ToString()); } catch { }
            return fails == 0 ? 0 : 1;
        }

        /// <summary>Renders desktop-overlay frames to PNG for visual checks.</summary>
        static int Render(string dir)
        {
            Directory.CreateDirectory(dir);
            var r = new DiceRenderer();
            const string hint = "送「人气票」摇骰子，点数决定主播的大冒险";
            Func<long, string, string, int, string, string, long, Dictionary<string, object>> st = (el, user, gift, face, tier, text, queue) =>
                new Dictionary<string, object> {
                    { "active", true }, { "id", 3000L + face }, { "elapsed", el }, { "duration", 25000 }, { "user", user }, { "gift", gift },
                    { "face", face }, { "tier", tier }, { "text", text }, { "source", gift.Length > 0 ? "礼物" : "弹幕" },
                    { "queue", queue }, { "idleDice", true }, { "hint", hint } };
            var frames = new List<KeyValuePair<string, Dictionary<string, object>>>();
            frames.Add(new KeyValuePair<string, Dictionary<string, object>>("idle", new Dictionary<string, object> { { "active", false }, { "idleDice", true }, { "queue", 0 }, { "hint", hint } }));
            foreach (var t in new long[] { 900, 1400, 2600, 3300, 7000 })
                frames.Add(new KeyValuePair<string, Dictionary<string, object>>("a" + t, st(t, "润悦诗风", "人气票", 6, "终极大冒险", "接下来十分钟都用夹子音说话", 1)));
            string[] tiers = { "小试牛刀", "有点意思", "渐入佳境", "认真挑战", "高能预警", "终极大冒险" };
            for (int f = 1; f <= 6; f++)
                frames.Add(new KeyValuePair<string, Dictionary<string, object>>("face" + f, st(2600, "小鱼干", "人气票", f, tiers[f - 1], "对镜头比一个超大的爱心", 0)));
            foreach (var f in frames)
            {
                using (var bmp = new Bitmap(DiceRenderer.W, DiceRenderer.H, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                        for (int i = 0; i < 25; i++) { g.Clear(Color.Transparent); r.Render(g, f.Value, 5000 + i * 33, f.Key == "idle"); }
                    bmp.Save(Path.Combine(dir, f.Key + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            Console.WriteLine("rendered " + frames.Count + " frames");
            return 0;
        }

        static void Body(string[] args)
        {
            // --- WBI (vector from bilibili-API-collect docs)
            var mixin = Wbi.MixinKey("7cd084941338484aae1ad9425b84077c" + "4932caff0ff746eab6f01bf08b70ac45");
            Check("wbi mixin", mixin == "ea1db124af3c7062474693fa704f4ff8", mixin);
            var signed = Wbi.Sign(new Dictionary<string, string> { { "foo", "114" }, { "bar", "514" }, { "zab", "1919810" } },
                "7cd084941338484aae1ad9425b84077c", "4932caff0ff746eab6f01bf08b70ac45", 1702204169);
            Check("wbi sign", signed == "bar=514&foo=114&wts=1702204169&zab=1919810&w_rid=8f6f2b5b3d485fe1886cec6a0be8c5d4", signed);
            Check("wbi key from url", Wbi.KeyFromUrl("https://i0.hdslb.com/bfs/wbi/7cd084941338484aae1ad9425b84077c.png") == "7cd084941338484aae1ad9425b84077c");

            // --- room input
            Check("room digits", BiliSession.ParseRoom(" 21452505 ") == 21452505);
            Check("room url", BiliSession.ParseRoom("https://live.bilibili.com/21452505?spm_id_from=333") == 21452505);
            Check("room h5 url", BiliSession.ParseRoom("https://live.bilibili.com/h5/7734200") == 7734200);
            Check("room invalid", BiliSession.ParseRoom("身份码ABCD") == 0);

            // --- packets
            var auth = Packet.Make(7, Encoding.UTF8.GetBytes("{\"roomid\":1}"));
            var fr = Packet.Parse(auth);
            Check("packet roundtrip", fr.Count == 1 && fr[0].Op == 7 && Encoding.UTF8.GetString(fr[0].Body) == "{\"roomid\":1}");
            string dm = "{\"cmd\":\"DANMU_MSG\",\"info\":[[0,1,25,16777215,1700000000000,0,0,\"x\",0,0,0,\"\",0,\"{}\",\"{}\",{\"user\":{\"uid\":42,\"base\":{\"name\":\"小鱼干\"}}}],\"答案之书 明天会下雨吗\",[42,\"小鱼干\",0,0,0,10000,1,\"\"]]}";
            string dmOld = "{\"cmd\":\"DANMU_MSG:4:0:2:2:2:0\",\"info\":[[0,1,25],\"#答案：要不要换工作\",[7,\"老观众\",0]]}";
            string gift = "{\"cmd\":\"SEND_GIFT\",\"data\":{\"uid\":9,\"uname\":\"土豪\",\"giftName\":\"小花花\",\"num\":3,\"blind_gift\":null}}";
            string blind = "{\"cmd\":\"SEND_GIFT\",\"data\":{\"uid\":9,\"uname\":\"土豪\",\"giftName\":\"爱心抱枕\",\"num\":1,\"blind_gift\":{\"original_gift_name\":\"心动盲盒\"}}}";
            string sc = "{\"cmd\":\"SUPER_CHAT_MESSAGE\",\"data\":{\"uid\":5,\"message\":\"我能考上研究生吗\",\"user_info\":{\"uname\":\"考研人\"}}}";
            string guard = "{\"cmd\":\"GUARD_BUY\",\"data\":{\"uid\":6,\"username\":\"舰长大人\",\"gift_name\":\"舰长\",\"num\":1}}";
            var inner = new List<byte>();
            foreach (var m in new[] { dm, dmOld, gift, blind, sc, guard, "{\"cmd\":\"INTERACT_WORD\",\"data\":{}}" })
                inner.AddRange(Packet.Make(5, Encoding.UTF8.GetBytes(m)));
            var z = Packet.Deflate(inner.ToArray());
            var wrapped = Packet.Make(5, z);
            wrapped[7] = 2; // ver = 2 (zlib)
            var all = new List<byte>(Packet.Make(3, new byte[] { 0, 0, 1, 0 }));
            all.AddRange(wrapped);
            var frames = Packet.Parse(all.ToArray());
            Check("zlib nested frames", frames.Count == 8, "count=" + frames.Count);
            var evs = frames.Where(f => f.Op == 5).Select(f => LiveParser.Parse(Encoding.UTF8.GetString(f.Body))).ToList();
            Check("danmaku parse", evs[0] != null && evs[0].Kind == "danmaku" && evs[0].User == "小鱼干" && evs[0].Uid == 42 && evs[0].Text == "答案之书 明天会下雨吗");
            Check("danmaku old format", evs[1] != null && evs[1].User == "老观众" && evs[1].Text == "#答案：要不要换工作");
            Check("gift parse", evs[2] != null && evs[2].Kind == "gift" && evs[2].Gift == "小花花" && evs[2].Num == 3);
            Check("blind box uses original name", evs[3] != null && evs[3].Gift == "心动盲盒" && evs[3].Text == "爱心抱枕");
            Check("sc parse", evs[4] != null && evs[4].Kind == "sc" && evs[4].User == "考研人");
            Check("guard parse", evs[5] != null && evs[5].Kind == "guard" && evs[5].User == "舰长大人");
            Check("ignored cmd", evs[6] == null);
            // --- SEND_GIFT_V2 (protobuf) — e.g. 人气票
            var userPb = new List<byte>(); Proto.WriteNum(userPb, 1, 77); Proto.WriteText(userPb, 3, "润悦诗风");
            var item = new List<byte>(); Proto.WriteNum(item, 1, 31531); Proto.WriteText(item, 2, "人气票"); Proto.WriteNum(item, 3, 1); Proto.WriteText(item, 9, "1730000000123456");
            var item2 = new List<byte>(); Proto.WriteText(item2, 2, "小花花"); Proto.WriteNum(item2, 3, 5); Proto.WriteText(item2, 9, "1730000000999999");
            var top = new List<byte>(); Proto.WriteNum(top, 1, 77); Proto.WriteNum(top, 2, 12345); Proto.WriteBytes(top, 9, userPb.ToArray()); Proto.WriteBytes(top, 10, item.ToArray()); Proto.WriteBytes(top, 10, item2.ToArray());
            var v2 = "{\"cmd\":\"SEND_GIFT_V2\",\"data\":{\"pb\":\"" + Convert.ToBase64String(top.ToArray()) + "\"}}";
            var v2ev = LiveParser.ParseAll(v2);
            Check("gift v2 parse", v2ev.Count == 2 && v2ev[0].Kind == "gift" && v2ev[0].Gift == "人气票" && v2ev[0].User == "润悦诗风" && v2ev[0].Uid == 77 && v2ev[0].Num == 1 && v2ev[0].Tid == "1730000000123456",
                v2ev.Count > 0 ? v2ev[0].Gift + "|" + v2ev[0].User + "|" + v2ev[0].Uid + "|" + v2ev[0].Num + "|" + v2ev[0].Tid : "none");
            Check("gift v2 second item", v2ev.Count == 2 && v2ev[1].Gift == "小花花" && v2ev[1].Num == 5);
            Check("gift v2 bad pb ignored", LiveParser.ParseAll("{\"cmd\":\"SEND_GIFT_V2\",\"data\":{}}").Count == 0);
            bool pbThrew = false;
            try { new Proto(new byte[] { 0x12, 0x50, 0x01 }); } catch (BiliException) { pbThrew = true; }
            Check("protobuf truncated rejected", pbThrew);
            var dd = new LiveClient(new BiliSession(Path.Combine(Paths.Dir, "test-login.dat")));
            var v1same = new LiveEvent { Kind = "gift", Uid = 77, Gift = "人气票", Num = 1, Tid = "1730000000123456" };
            Check("dedupe first", !dd.Duplicate(v2ev[0]));
            Check("dedupe v1+v2 same tid", dd.Duplicate(v1same));
            Check("dedupe other gift", !dd.Duplicate(v2ev[1]));
            var noTid1 = new LiveEvent { Kind = "gift", Uid = 9, Gift = "人气票", Num = 1 };
            Check("dedupe no tid burst", !dd.Duplicate(noTid1) && dd.Duplicate(new LiveEvent { Kind = "gift", Uid = 9, Gift = "人气票", Num = 1 }));

            bool threw = false;
            try { var bad = Packet.Make(5, new byte[4]); bad[3] = 200; Packet.Parse(bad); } catch (BiliException) { threw = true; }
            Check("truncated packet rejected", threw);

            // --- dice book
            var book = DiceBook.Parse(DiceBook.Embedded("dice.txt"));
            Check("6 tiers", book.Length == 6);
            Check("5 dares each", book.All(t => t.Dares.Count == 5), string.Join(",", book.Select(t => t.Dares.Count)));
            Check("tier names", book[0].Name == "小试牛刀" && book[5].Name == "终极大冒险", book[0].Name + "|" + book[5].Name);
            var custom = DiceBook.Parse("# c\n[1]\na\nb\n【２点：哈哈】\nc\n【6点】\nd\n");
            Check("parse variants", custom[0].Dares.Count == 2 && custom[1].Name == "哈哈" && custom[1].Dares[0] == "c" && custom[5].Name == "终极大冒险" && custom[5].Dares[0] == "d" && custom[2].Dares.Count == 0,
                string.Join("|", custom.Select(t => t.Name + ":" + t.Dares.Count)));

            // --- engine
            var s = new Settings();
            s.Normalize();
            Check("default gift 人气票", s.GiftNames == "人气票" && s.RollKeywords == "");
            int rr0 = 0;
            var e = new DiceEngine(s, n => (rr0++) % n);
            e.SetTiers(book);
            Check("gift match", e.GiftMatches("人气票") && !e.GiftMatches("小花花") && e.GiftMatches("爱心抱枕", "人气票"));
            s.GiftNames = "*"; Check("gift any", e.GiftMatches("辣条")); s.GiftNames = "人气票";
            Check("no keyword → danmaku never rolls", !e.Match("摇骰子"));
            s.RollKeywords = "摇骰子,摇一摇";
            Check("keyword", e.Match("摇骰子") && e.Match("摇一摇！") && e.Match("搖骰子") && !e.Match("摇骰子好玩") && !e.Match("主播好"));
            Check("hint", s.AutoHint().Contains("人气票") && s.AutoHint().Contains("摇骰子"), s.AutoHint());
            var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var r1 = e.Submit("礼物", 1, "A", "人气票", 0, t0, true);
            var st1 = e.State(t0.AddSeconds(1));
            int f1 = (int)st1["face"];
            Check("roll starts", r1 == "开始摇骰子" && (bool)st1["active"] && f1 >= 1 && f1 <= 6 && (string)st1["gift"] == "人气票", r1);
            Check("dare from that tier", book[f1 - 1].Dares.Contains((string)st1["text"]) && (string)st1["tier"] == book[f1 - 1].Name, f1 + " " + st1["text"]);
            Check("gift bypasses cooldown", e.Submit("礼物", 1, "A", "人气票", 0, t0.AddSeconds(2), true).StartsWith("已排队"));
            Check("danmaku cooldown", e.Submit("弹幕", 2, "B", "", 0, t0.AddSeconds(2), false).StartsWith("已排队") && e.Submit("弹幕", 2, "B", "", 0, t0.AddSeconds(3), false).StartsWith("冷却中"));
            e.Skip(t0.AddSeconds(4)); e.Tick(t0.AddSeconds(5));
            Check("queue advances", e.Current != null && e.Current.User == "A");
            e.ClearQueue(); e.Skip(t0.AddSeconds(6));
            e.Submit("测试", 0, "主播测试", "", 6, t0.AddSeconds(8), true); e.Tick(t0.AddSeconds(8));
            Check("forced face", e.Current != null && e.Current.Face == 6 && book[5].Dares.Contains(e.Current.Text));
            s.Blocklist = "坏人";
            Check("blocklist", e.Submit("礼物", 9, "我是坏人", "人气票", 0, t0.AddSeconds(9), true).StartsWith("名字含屏蔽词"));
            s.Blocklist = "";
            // empty tier falls back to a neighbour
            var sparse = DiceBook.Parse("【1点】\na\n【6点】\nz\n");
            var e3 = new DiceEngine(new Settings(), n => 0); e3.Settings.Normalize(); e3.SetTiers(sparse);
            e3.Submit("测试", 0, "x", "", 3, t0, true); e3.Tick(t0);
            Check("empty tier fallback", e3.Current != null && (e3.Current.Text == "a" || e3.Current.Text == "z"), e3.Current == null ? "null" : e3.Current.Text);

            // distribution with real RNG
            var e2 = new DiceEngine(new Settings()); e2.Settings.Normalize(); e2.Settings.MaxQueue = 200; e2.SetTiers(book);
            var counts = new int[7]; var tt = t0; string last = null; bool rep = false;
            for (int i = 0; i < 600; i++)
            {
                e2.Submit("测试", 0, "x", "", 0, tt, true); e2.Tick(tt);
                counts[e2.Current.Face]++; if (e2.Current.Text == last) rep = true; last = e2.Current.Text;
                e2.Skip(tt); tt = tt.AddSeconds(1);
            }
            Check("all faces appear fairly", Enumerable.Range(1, 6).All(f => counts[f] > 60 && counts[f] < 140), string.Join(",", counts.Skip(1)));
            Check("no immediate repeat dare", !rep);

            var js = Json.Write(new Settings { Room = "123", GiftNames = "人气票,小花花", DisplaySeconds = 40 });
            var back = Json.To<Settings>(js);
            Check("settings roundtrip", back.Room == "123" && back.GiftNames == "人气票,小花花" && back.DisplaySeconds == 40, js);

            Check("redact", !CrashLog.Redact("SESSDATA=abc%2C123; bili_jct=xyz").Contains("abc"));

            // --- QR
            var qrUrl = "https://account.bilibili.com/h5/account-pc/login/scan-web?navhide=1&callback=close&qrcode_key=0123456789abcdef0123456789abcdef&from=";
            var qr = QrCode.Encode(qrUrl, 1);
            File.WriteAllText(Path.Combine(Paths.Dir, "qr-test.txt"), qrUrl + "\n" + qr.ToText());
            Check("qr size", qr.Size >= 21, qr.Size.ToString());

            // --- local server
            var srv = new LocalServer(() => Json.Write(e.State(DateTime.UtcNow)));
            srv.Start(0);
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                var page = wc.DownloadString(srv.Url);
                Check("server page", page.Contains("骰子") && page.Contains("/state"));
                var state = wc.DownloadString(srv.Url + "state");
                Check("server state json", state.Contains("\"active\""), state);
                bool nf = false;
                try { wc.DownloadString(srv.Url + "nope"); } catch (WebException we) { nf = ((HttpWebResponse)we.Response).StatusCode == HttpStatusCode.NotFound; }
                Check("server 404", nf);
                var css = wc.DownloadString(srv.Url + "fonts.css");
                Check("font css", css.Contains("/fonts/zcool.ttf"));
                var font = wc.DownloadData(srv.Url + "fonts/zcool.ttf");
                Check("font file", font.Length > 1000000 && font[0] == 0 && font[1] == 1 && font[2] == 0 && font[3] == 0);
            }
            srv.Stop();

            // --- optional socket test against a mock server
            NetMode.Mode = "direct";
            Check("net direct no proxy", NetMode.Proxy() == null && NetMode.Label() == "直连");
            NetMode.Mode = "auto"; NetMode.AutoUseProxy = false;
            Check("net auto direct", NetMode.Proxy() == null && NetMode.Label() == "自动·直连");
            NetMode.AutoUseProxy = true;
            Check("net auto proxy label", NetMode.Label() == "自动·系统代理");
            Check("settings net default", new Settings().NetworkMode == "auto");
            var defs = new Settings(); defs.Normalize();
            Check("auto connect default on", defs.AutoConnect);
            Check("overlay defaults", defs.OverlayVisible && !defs.OverlayLocked && Math.Abs(defs.OverlayScale - 0.6) < 1e-9 && defs.OverlayX == -1);
            var badScale = new Settings { OverlayScale = 9 }; badScale.Normalize();
            Check("overlay scale clamp", Math.Abs(badScale.OverlayScale - 0.6) < 1e-9);
            var rt = Json.To<Settings>(Json.Write(new Settings { OverlayX = 120, OverlayY = 40, OverlayScale = 0.85, OverlayLocked = true }));
            Check("overlay settings roundtrip", rt.OverlayX == 120 && rt.OverlayY == 40 && Math.Abs(rt.OverlayScale - 0.85) < 1e-9 && rt.OverlayLocked);
            Check("symbol fallback", CuteFont.IsSymbol("♡") && CuteFont.IsSymbol("😊") && !CuteFont.IsSymbol("答"));
            using (var rb = new Bitmap(DiceRenderer.W, DiceRenderer.H))
            using (var rg = Graphics.FromImage(rb))
            {
                var rr = new DiceRenderer();
                var sd = new Dictionary<string, object> { { "active", true }, { "id", 5L }, { "elapsed", 7000L }, { "duration", 25000 }, { "user", "u" }, { "gift", "人气票" }, { "face", 4 }, { "tier", "认真挑战" }, { "text", "原地做 10 个深蹲" }, { "source", "礼物" }, { "queue", 0L }, { "idleDice", true }, { "hint", "h" } };
                rr.Render(rg, sd, 1000, false);
                int painted = 0;
                for (int y = 0; y < rb.Height; y += 10) for (int x = 0; x < rb.Width; x += 10) if (rb.GetPixel(x, y).A > 0) painted++;
                Check("native renderer draws", painted > 1500, painted.ToString());
            }
            var badNet = new Settings { NetworkMode = "weird" }; badNet.Normalize();
            Check("settings net normalize", badNet.NetworkMode == "auto");
            NetMode.Mode = "direct";

            if (args.Length > 2 && args[1] == "--socket")
            {
                var client = new LiveClient(new BiliSession(Path.Combine(Paths.Dir, "test-login.dat")));
                var got = new List<LiveEvent>();
                bool authed = false;
                client.Event += ev => { lock (got) got.Add(ev); };
                client.Log += l => Console.WriteLine("  log: " + l);
                var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                var task = client.TestSocket(args[2], 12345, cts.Token, () => authed = true);
                try { task.Wait(); } catch (AggregateException ax) { Console.WriteLine("  socket ended: " + ax.InnerException.GetType().Name + " " + ax.InnerException.Message); }
                Check("socket authed", authed);
                lock (got)
                {
                    Check("socket history", client.History().Length >= 0);
                Check("socket events", got.Count >= 3 && got.Any(x => x.Kind == "danmaku" && x.User == "测试观众") && got.Any(x => x.Kind == "gift"), "events=" + got.Count);
                    Check("socket gift v2", got.Any(x => x.Kind == "gift" && x.Gift == "人气票" && x.User == "润悦诗风"), string.Join(",", got.Select(x => x.Kind + ":" + x.Gift)));
                    Check("socket v1/v2 dedupe", got.Count(x => x.Gift == "人气票") == 1, got.Count(x => x.Gift == "人气票").ToString());
                    Console.WriteLine(client.Stats());
                }
            }
        }
    }
}
