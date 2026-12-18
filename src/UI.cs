using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiceDare
{
    public class MainForm : Form
    {
        readonly Settings settings;
        readonly DiceEngine engine;
        readonly BiliSession session;
        readonly LiveClient live;
        readonly LocalServer server;

        TextBox roomBox, urlBox, giftBox, rollKwBox, hintBox, blockBox;
        Button connectBtn, loginBtn, logoutBtn;
        Label statusLabel, loginLabel, deckCountLabel, nowLabel;
        CheckBox danmakuChk, guardChk, scChk, showUserChk, idleChk;
        NumericUpDown cooldownNum, displayNum, queueNum, faceNum;
        ComboBox netBox;
        CheckBox autoChk, overlayChk, lockChk;
        NumericUpDown sizeNum;
        DesktopOverlay overlay;
        bool syncingSize;
        static bool IsWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }
        static readonly string[] NetModes = { "auto", "direct", "system" };
        ListBox logList;
        System.Windows.Forms.Timer tick;
        bool connected;

        static readonly Color Accent = Color.FromArgb(232, 70, 136);
        static readonly Color Soft = Color.FromArgb(150, 118, 150);

        public MainForm()
        {
            settings = Settings.Load();
            engine = new DiceEngine(settings);
            string note;
            engine.SetTiers(DiceBook.Load(out note));
            session = new BiliSession(Paths.Login);
            live = new LiveClient(session);
            server = new LocalServer(() => Json.Write(engine.State(DateTime.UtcNow)));

            Text = AppInfo.Title + " " + AppInfo.Version;
            Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1000, 720);
            MinimumSize = new Size(900, 600);
            BackColor = Color.FromArgb(255, 245, 250);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
            LoadControls();

            try
            {
                server.Start(settings.Port);
                if (settings.Port != server.Port) { settings.Port = server.Port; TrySave(); }
                urlBox.Text = server.Url;
            }
            catch (Exception ex)
            {
                urlBox.Text = "画面服务启动失败";
                AddLog(ex.Message);
                CrashLog.Write("画面服务", ex);
            }
            UpdateCounts();
            if (note.Length > 0) AddLog(note);
            AddLog("欢迎使用！第一次用请点右下角的「使用说明」");

            live.Status += (s, ok) => Ui(() => { statusLabel.Text = s; statusLabel.ForeColor = ok ? Color.FromArgb(30, 120, 60) : Soft; });
            live.Log += s => Ui(() => AddLog(s));
            live.Event += OnLiveEvent;
            engine.Started += r => Ui(() => AddLog("【摇骰子】" + r.User + (r.Gift.Length > 0 ? "（" + r.Gift + "）" : "") + " → " + r.Face + " 点 · " + r.Tier + "：" + r.Text));

            tick = new System.Windows.Forms.Timer { Interval = 250 };
            tick.Tick += (s, e) => UpdateNow();
            tick.Start();

            Shown += (s, e) =>
            {
                CheckLogin();
                UpdateOverlay();
                if (settings.AutoConnect && BiliSession.ParseRoom(settings.Room) > 0)
                {
                    AddLog("自动连接上次的直播间 " + settings.Room);
                    ToggleConnect();
                }
            };
            FormClosing += (s, e) =>
            {
                live.Stop(); server.Stop();
                try { ReadControls(); settings.Save(); } catch { }
                if (overlay != null) { try { overlay.Close(); } catch { } }
            };
        }

        void Ui(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch { }
        }

        // ---------------- layout ----------------
        static Label L(string t, Color? c = null, bool bold = false)
        {
            var l = new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };
            if (c.HasValue) l.ForeColor = c.Value;
            if (bold) l.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            return l;
        }

        static Button B(string t, EventHandler h, int w = 0)
        {
            var b = new Button { Text = t, AutoSize = w == 0, Height = 28, Margin = new Padding(3, 3, 3, 3), FlatStyle = FlatStyle.System };
            if (w > 0) b.Width = w;
            else b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(6, 0, 6, 0);
            b.Click += h;
            return b;
        }

        static CheckBox C(string t) { return new CheckBox { Text = t, AutoSize = true, Margin = new Padding(3, 4, 3, 2) }; }

        static NumericUpDown N(int min, int max)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Width = 80, Margin = new Padding(3, 3, 3, 3) };
        }

        static TableLayoutPanel Grid(params float[] percentCols)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = percentCols.Length, Padding = new Padding(4) };
            foreach (var p in percentCols)
                t.ColumnStyles.Add(p < 0 ? new ColumnStyle(SizeType.AutoSize) : new ColumnStyle(SizeType.Percent, p));
            return t;
        }

        static GroupBox Group(string title, Control content)
        {
            var g = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 6, 8, 8), Margin = new Padding(0, 0, 0, 8) };
            g.Controls.Add(content);
            return g;
        }

        static FlowLayoutPanel Row(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0), Dock = DockStyle.Fill };
            f.Controls.AddRange(cs);
            return f;
        }

        void AddRow(TableLayoutPanel t, Control a, Control b = null, int span = 0)
        {
            int r = t.RowCount++;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(a, 0, r);
            if (b != null) t.Controls.Add(b, 1, r);
            else if (span > 1) t.SetColumnSpan(a, span);
        }

        void BuildUi()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            var left = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(0, 0, 8, 0) };
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(left, 0, 0);
            root.Controls.Add(right, 1, 0);

            // --- 直播间
            var g1 = Grid(-1, 100);
            roomBox = new TextBox { Width = 200, Margin = new Padding(3, 4, 3, 3) };
            roomBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ToggleConnect(); } };
            connectBtn = B("连接", (s, e) => ToggleConnect(), 80);
            AddRow(g1, L("直播间号"), Row(roomBox, connectBtn));
            netBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, Margin = new Padding(3, 4, 3, 3) };
            netBox.Items.AddRange(new object[] { "自动", "直连", "系统代理" });
            AddRow(g1, L("网络"), Row(netBox, L("开了加速器/代理连不上时，换一种试试", Soft)));
            statusLabel = L("未连接", Soft);
            AddRow(g1, L("状态"), statusLabel);
            loginLabel = L("正在检查登录…", Soft);
            loginBtn = B("扫码登录", (s, e) => ShowLogin());
            logoutBtn = B("退出登录", (s, e) => Logout());
            autoChk = C("打开软件时自动连接上次的直播间");
            AddRow(g1, new Label(), autoChk);
            AddRow(g1, L("B站账号"), Row(loginLabel, L("（可选）", Soft)));
            AddRow(g1, new Label(), Row(loginBtn, logoutBtn, B("复制诊断", (s, e) => CopyDiagnostics())));
            AddRow(g1, L("填写直播间号或 live.bilibili.com 直播间链接；身份码不能用于网页直连。", Soft), null, 2);
            AddRow(g1, L("扫码登录后观众名字才不会被B站打码（建议用小号）。", Soft), null, 2);

            // --- OBS
            var g2 = Grid(100);
            urlBox = new TextBox { ReadOnly = true, Width = 230, Margin = new Padding(3, 4, 3, 3) };
            AddRow(g2, Row(urlBox, B("复制地址", (s, e) => CopyUrl()), B("浏览器预览", (s, e) => Open(urlBox.Text))));
            AddRow(g2, L("OBS 添加「浏览器」来源，粘贴地址，宽 1000、高 700。", Soft));

            // --- 玩法
            var g3 = Grid(-1, 100);
            giftBox = new TextBox { Width = 220, Margin = new Padding(3, 4, 3, 3) };
            AddRow(g3, L("送礼摇骰子"), giftBox);
            AddRow(g3, new Label(), L("填礼物名（如 人气票），逗号分隔；* 表示任意礼物。\n送一次摇一次，不受冷却限制。", Soft));
            rollKwBox = new TextBox { Width = 220, Margin = new Padding(3, 4, 3, 3) };
            AddRow(g3, L("弹幕关键词"), rollKwBox);
            AddRow(g3, new Label(), L("可选。比如填「摇骰子」，观众发这条弹幕也能摇（受冷却限制）；留空则只能送礼摇。", Soft));
            guardChk = C("上舰（舰长/提督/总督）也摇一次");
            scChk = C("醒目留言（SC）也摇一次");
            AddRow(g3, new Label(), guardChk);
            AddRow(g3, new Label(), scChk);
            cooldownNum = N(0, 3600); displayNum = N(8, 600); queueNum = N(1, 200);
            AddRow(g3, L("弹幕冷却"), Row(cooldownNum, L("秒（只限制弹幕关键词；礼物/SC/上舰不限制）", Soft)));
            AddRow(g3, L("每次展示"), Row(displayNum, L("秒（含摇骰子动画约 3.5 秒；完成后可点「完成 / 下一位」）", Soft)));
            AddRow(g3, L("最多排队"), Row(queueNum, L("人", Soft)));
            showUserChk = C("画面显示观众名字和礼物");
            AddRow(g3, L("画面"), showUserChk);
            idleChk = C("没人摇的时候显示漂浮的骰子和提示");
            AddRow(g3, new Label(), idleChk);
            danmakuChk = C("在记录里显示收到的所有弹幕（排查用）");
            AddRow(g3, new Label(), danmakuChk);
            hintBox = new TextBox { Width = 220, Margin = new Padding(3, 4, 3, 3) };
            AddRow(g3, L("提示文字"), hintBox);
            AddRow(g3, new Label(), L("留空自动生成，例如：送「人气票」摇骰子，点数决定主播的大冒险", Soft));
            blockBox = new TextBox { Width = 220, Margin = new Padding(3, 4, 3, 3) };
            AddRow(g3, L("屏蔽名字"), blockBox);
            AddRow(g3, new Label(), Row(B("保存设置", (s, e) => SaveSettings(), 100)));

            // --- 题库
            var g4 = Grid(100);
            deckCountLabel = L("题库");
            AddRow(g4, deckCountLabel);
            AddRow(g4, Row(B("打开题库", (s, e) => OpenDice()), B("重新载入题库", (s, e) => ReloadDice())));
            AddRow(g4, L("dice.txt 里【1点 · 小试牛刀】到【6点 · 终极大冒险】各是一档，\n每档下面一行一个大冒险，摇到几点就从那档里随机抽。", Soft));

            left.Controls.Add(Group("题库", g4));
            left.Controls.Add(Group("玩法设置", g3));
            left.Controls.Add(Group("放进 OBS（浏览器来源）", g2));

            // --- 桌面透明骰子（像鸭鸭的透明水层）
            var g7 = Grid(-1, 100);
            overlayChk = C("显示桌面透明骰子（和鸭鸭的透明水层一样浮在桌面最上层）");
            lockChk = C("锁定位置并开启鼠标穿透");
            sizeNum = N(30, 200);
            sizeNum.Increment = 5;
            AddRow(g7, new Label(), overlayChk);
            AddRow(g7, new Label(), lockChk);
            AddRow(g7, L("大小"), Row(sizeNum, L("%", Soft), B("重新摆放", (s, e) => { if (overlay != null) { overlay.Recenter(); AddLog("透明骰子已放回屏幕中央"); } })));
            AddRow(g7, new Label(), L("取消锁定后：按住骰子拖动位置，鼠标滚轮缩放。\n直播姬或 OBS 用「显示器采集」就能直接拍到它。", Soft));
            overlayChk.CheckedChanged += (s, e) => { settings.OverlayVisible = overlayChk.Checked; TrySave(); UpdateOverlay(); };
            lockChk.CheckedChanged += (s, e) =>
            {
                settings.OverlayLocked = lockChk.Checked;
                if (overlay != null) overlay.SetLocked(lockChk.Checked);
                TrySave();
                AddLog(lockChk.Checked ? "透明骰子已锁定，鼠标可以穿透" : "透明骰子已解锁：按住拖动，滚轮缩放");
            };
            sizeNum.ValueChanged += (s, e) =>
            {
                if (syncingSize) return;
                settings.OverlayScale = (double)sizeNum.Value / 100.0;
                if (overlay != null) overlay.ApplyScale(settings.OverlayScale, true);
                TrySave();
            };
            left.Controls.Add(Group("桌面透明骰子", g7));
            left.Controls.Add(Group("直播间", g1));

            // --- 右侧：测试 + 记录
            var g5 = Grid(100);
            faceNum = N(1, 6);
            faceNum.Width = 60;
            faceNum.Value = 6;
            AddRow(g5, Row(B("摇一次", (s, e) => TestRoll(0), 90), L("    指定"), faceNum, L("点"), B("摇出这个点数", (s, e) => TestRoll((int)faceNum.Value))));
            AddRow(g5, Row(B("完成 / 下一位", (s, e) => engine.Skip(DateTime.UtcNow)), B("清空排队", (s, e) => { engine.ClearQueue(); AddLog("已清空排队"); })));
            nowLabel = L("空闲", Accent, true);
            AddRow(g5, nowLabel);
            var gb5 = Group("测试与控制", g5);
            gb5.Dock = DockStyle.Fill;
            right.Controls.Add(gb5, 0, 0);

            var spacer = new Panel { Height = 4, Dock = DockStyle.Fill };
            right.Controls.Add(spacer, 0, 1);

            var logPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            logPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            logPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.FixedSingle };
            logPanel.Controls.Add(logList, 0, 0);
            logPanel.Controls.Add(Row(B("复制记录", (s, e) => CopyLog()), B("打开文件夹", (s, e) => Open(Paths.Dir)), B("使用说明", (s, e) => OpenGuide())), 0, 1);
            var gb6 = new GroupBox { Text = "摇骰子记录", Dock = DockStyle.Fill, Padding = new Padding(8, 6, 8, 8) };
            gb6.Controls.Add(logPanel);
            right.Controls.Add(gb6, 0, 2);
        }

        // ---------------- settings ----------------
        void LoadControls()
        {
            roomBox.Text = settings.Room;
            giftBox.Text = settings.GiftNames;
            rollKwBox.Text = settings.RollKeywords;
            danmakuChk.Checked = settings.ShowDanmaku;
            autoChk.Checked = settings.AutoConnect;
            overlayChk.Checked = settings.OverlayVisible;
            lockChk.Checked = settings.OverlayLocked;
            syncingSize = true;
            sizeNum.Value = (decimal)Math.Max(30, Math.Min(200, Math.Round(settings.OverlayScale * 100)));
            syncingSize = false;
            netBox.SelectedIndex = Math.Max(0, Array.IndexOf(NetModes, settings.NetworkMode));
            NetMode.Mode = settings.NetworkMode;
            netBox.SelectedIndexChanged += (s, e) => NetworkChanged();
            cooldownNum.Value = settings.UserCooldown;
            displayNum.Value = settings.DisplaySeconds;
            queueNum.Value = settings.MaxQueue;
            guardChk.Checked = settings.GuardTriggers;
            scChk.Checked = settings.SuperChatTriggers;
            showUserChk.Checked = settings.ShowUserName;
            idleChk.Checked = settings.IdleDice;
            hintBox.Text = settings.IdleHint;
            blockBox.Text = settings.Blocklist;
        }

        void ReadControls()
        {
            settings.Room = roomBox.Text.Trim();
            settings.GiftNames = giftBox.Text.Trim();
            settings.RollKeywords = rollKwBox.Text.Trim();
            settings.ShowDanmaku = danmakuChk.Checked;
            settings.AutoConnect = autoChk.Checked;
            settings.NetworkMode = NetModes[Math.Max(0, netBox.SelectedIndex)];
            settings.UserCooldown = (int)cooldownNum.Value;
            settings.DisplaySeconds = (int)displayNum.Value;
            settings.MaxQueue = (int)queueNum.Value;
            settings.GuardTriggers = guardChk.Checked;
            settings.SuperChatTriggers = scChk.Checked;
            settings.ShowUserName = showUserChk.Checked;
            settings.IdleDice = idleChk.Checked;
            settings.IdleHint = hintBox.Text.Trim();
            settings.Blocklist = blockBox.Text.Trim();
            settings.Normalize();
        }

        bool TrySave()
        {
            try { settings.Save(); return true; }
            catch (Exception ex) { CrashLog.Write("保存设置", ex); AddLog("保存失败，请检查磁盘空间或目录权限"); return false; }
        }

        void SaveSettings()
        {
            ReadControls();
            if (settings.GiftNames.Trim().Length == 0 && settings.RollKeywords.Trim().Length == 0 && !settings.SuperChatTriggers && !settings.GuardTriggers)
                AddLog("提醒：礼物和关键词都没填，观众暂时无法摇骰子");
            if (TrySave()) AddLog("设置已保存，立即生效");
        }

        // ---------------- live ----------------
        void ToggleConnect()
        {
            if (connected)
            {
                live.Stop();
                connected = false;
                connectBtn.Text = "连接";
                roomBox.Enabled = true;
                statusLabel.Text = "未连接";
                statusLabel.ForeColor = Soft;
                return;
            }
            var room = BiliSession.ParseRoom(roomBox.Text);
            if (room <= 0)
            {
                MessageBox.Show(this, "请填写直播间号或直播间链接。这版使用网页直连，不接受身份码。\n\n例如 21452505 或 https://live.bilibili.com/21452505", "直播间号", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ReadControls();
            TrySave();
            connected = true;
            connectBtn.Text = "断开";
            roomBox.Enabled = false;
            live.Start(room);
        }

        void OnLiveEvent(LiveEvent ev)
        {
            try
            {
                var now = DateTime.UtcNow;
                string result = null, what = null;
                if (ev.Kind == "danmaku")
                {
                    if (!engine.Match(ev.Text))
                    {
                        if (settings.ShowDanmaku) Ui(() => AddLog("弹幕 " + ev.User + "：" + ev.Text + "（未触发）"));
                        return;
                    }
                    what = ev.User + "：" + ev.Text;
                    result = engine.Submit("弹幕", ev.Uid, ev.User, "", 0, now, false);
                }
                else if (ev.Kind == "sc")
                {
                    if (!settings.SuperChatTriggers) return;
                    what = "SC " + ev.User + "：" + ev.Text;
                    result = engine.Submit("SC", ev.Uid, ev.User, "SC", 0, now, true);
                }
                else if (ev.Kind == "gift")
                {
                    if (!engine.GiftMatches(ev.Gift, ev.Text, ev.AltGift)) return;
                    what = ev.User + " 送出 " + ev.Text + " ×" + ev.Num;
                    result = engine.Submit("礼物", ev.Uid, ev.User, ev.Text, 0, now, true);
                }
                else if (ev.Kind == "guard")
                {
                    if (!settings.GuardTriggers) return;
                    what = ev.User + " 开通了 " + ev.Gift;
                    result = engine.Submit("舰长", ev.Uid, ev.User, ev.Gift, 0, now, true);
                }
                if (result != null) Ui(() => AddLog(what + " → " + result));
            }
            catch (Exception ex) { CrashLog.Write("处理互动", ex); }
        }

        // ---------------- login ----------------
        void CheckLogin()
        {
            Task.Run(() =>
            {
                string text; bool ok = false;
                try
                {
                    if (!session.HasLoginCookie) text = "未登录（观众名字会被打码）";
                    else
                    {
                        var info = session.RefreshNav();
                        ok = info.LoggedIn;
                        text = ok ? "已登录：" + info.Name : "登录已失效，请重新扫码";
                    }
                }
                catch (Exception ex) { text = session.HasLoginCookie ? "已保存登录（暂时无法验证：" + LiveClient.Describe(ex) + "）" : "未登录（观众名字会被打码）"; }
                Ui(() => SetLogin(text, ok || session.HasLoginCookie));
            });
        }

        void SetLogin(string text, bool hasLogin)
        {
            loginLabel.Text = text;
            loginLabel.ForeColor = hasLogin ? Color.FromArgb(30, 120, 60) : Soft;
            logoutBtn.Enabled = hasLogin;
            loginBtn.Text = hasLogin ? "重新扫码" : "扫码登录";
        }

        void ShowLogin()
        {
            using (var f = new LoginForm(session))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    SetLogin("已登录：" + (session.Info.Name ?? ""), true);
                    AddLog("扫码登录成功" + (connected ? "，重新连接直播间后生效" : ""));
                    if (connected) { ToggleConnect(); ToggleConnect(); }
                }
            }
        }

        void Logout()
        {
            if (MessageBox.Show(this, "退出后观众名字会被B站打码，确定退出登录吗？", "退出登录", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            session.Logout();
            SetLogin("未登录（观众名字会被打码）", false);
            AddLog("已退出登录");
        }

        // ---------------- misc ----------------
        void UpdateOverlay()
        {
            if (!IsWindows) return; // 透明窗口依赖 Windows 的逐像素透明
            try
            {
                if (settings.OverlayVisible)
                {
                    if (overlay == null || overlay.IsDisposed)
                    {
                        overlay = new DesktopOverlay(engine, settings);
                        overlay.Changed += () =>
                        {
                            syncingSize = true;
                            try { sizeNum.Value = (decimal)Math.Max(30, Math.Min(200, Math.Round(settings.OverlayScale * 100))); } catch { }
                            syncingSize = false;
                            TrySave();
                        };
                    }
                    overlay.Show();
                }
                else if (overlay != null && !overlay.IsDisposed) overlay.Hide();
            }
            catch (Exception ex)
            {
                CrashLog.Write("桌面透明骰子", ex);
                AddLog("桌面透明骰子打开失败：" + ex.Message);
            }
        }

        void NetworkChanged()
        {
            ReadControls();
            NetMode.Mode = settings.NetworkMode;
            NetMode.AutoUseProxy = true;
            TrySave();
            AddLog("网络已切换为：" + NetMode.Name(settings.NetworkMode));
            if (connected) { ToggleConnect(); ToggleConnect(); }
        }

        void CopyDiagnostics()
        {
            var sb = new StringBuilder();
            sb.AppendLine("== 摇骰子大冒险 诊断 ==");
            sb.AppendLine("版本：" + AppInfo.Version + "　时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("系统：" + Environment.OSVersion + "　.NET：" + Environment.Version + (Environment.Is64BitOperatingSystem ? "　64位" : "　32位"));
            sb.AppendLine("直播间：" + roomBox.Text.Trim() + "　网络：" + NetMode.Name(NetMode.Mode) + "（当前 " + NetMode.Label() + "）");
            sb.AppendLine("连接：" + (connected ? "已开启" : "未开启") + "　状态：" + statusLabel.Text);
            sb.AppendLine("账号：" + loginLabel.Text);
            sb.AppendLine("画面地址：" + urlBox.Text + "　题库 " + engine.TotalDares + " 条　排队：" + engine.QueueCount);
            try
            {
                var p = NetMode.Proxy();
                var proxied = p == null ? "无" : p.GetProxy(new Uri("https://api.live.bilibili.com/")).ToString();
                sb.AppendLine("代理：" + proxied);
            }
            catch { }
            sb.AppendLine();
            sb.AppendLine("礼物触发设置：[" + settings.GiftNames + "]　弹幕关键词：[" + settings.RollKeywords + "]");
            sb.AppendLine();
            sb.AppendLine("-- 收到的直播消息类型 --");
            sb.AppendLine(live.Stats());
            sb.AppendLine();
                        sb.AppendLine("-- 连接过程 --");
            var h = live.History();
            sb.AppendLine(h.Length > 0 ? h : "（还没有连接过）");
            sb.AppendLine();
            sb.AppendLine("-- 最近错误（error.log 末尾）--");
            try
            {
                if (File.Exists(Paths.ErrorLog))
                {
                    var lines = File.ReadAllLines(Paths.ErrorLog, Encoding.UTF8);
                    foreach (var l in lines.Skip(Math.Max(0, lines.Length - 30))) sb.AppendLine(l.Length > 400 ? l.Substring(0, 400) + "…" : l);
                }
                else sb.AppendLine("暂无错误记录");
            }
            catch { sb.AppendLine("无法读取错误记录"); }
            try { Clipboard.SetText(CrashLog.Redact(sb.ToString())); AddLog("诊断已复制，可以直接粘贴发给开发者（登录凭证已自动隐藏）"); }
            catch { AddLog("复制失败，请稍后重试。"); }
        }

        void TestRoll(int face)
        {
            ReadControls();
            var r = engine.Submit("测试", 0, "主播测试", "", face, DateTime.UtcNow, true);
            AddLog("主播测试：摇骰子" + (face > 0 ? "（指定 " + face + " 点）" : "") + " → " + r);
        }

        void UpdateCounts()
        {
            var t = engine.Tiers;
            deckCountLabel.Text = "共 " + engine.TotalDares + " 个大冒险：" + string.Join(" / ", Enumerable.Range(0, 6).Select(i => (i + 1) + "点 " + t[i].Dares.Count));
        }

        void OpenDice()
        {
            if (!File.Exists(Paths.Dice)) { string n; DiceBook.Load(out n); }
            Open(Paths.Dice);
        }

        void ReloadDice()
        {
            string note;
            engine.SetTiers(DiceBook.Load(out note));
            UpdateCounts();
            AddLog(note.Length > 0 ? note : "题库已重新载入，共 " + engine.TotalDares + " 个大冒险");
        }

        void OpenGuide()
        {
            try
            {
                var f = Path.Combine(Paths.Dir, "使用说明.html");
                File.WriteAllText(f, DiceBook.Embedded("guide.html"), new UTF8Encoding(false));
                Open(f);
            }
            catch (Exception ex) { CrashLog.Write("打开使用说明", ex); AddLog("打开使用说明失败：" + ex.Message); }
        }

        void UpdateNow()
        {
            engine.Tick(DateTime.UtcNow);
            var c = engine.Current;
            var qn = engine.QueueCount;
            nowLabel.Text = c == null ? (qn > 0 ? "准备摇下一个… 排队 " + qn : "空闲，等待送礼摇骰子") : ("正在展示：" + c.User + " → " + c.Face + " 点 · " + c.Tier + (qn > 0 ? "　｜ 排队 " + qn : ""));
        }

        void AddLog(string s)
        {
            logList.Items.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + s);
            while (logList.Items.Count > 400) logList.Items.RemoveAt(logList.Items.Count - 1);
        }

        void CopyLog()
        {
            var sb = new StringBuilder();
            for (int i = logList.Items.Count - 1; i >= 0; i--) sb.AppendLine(logList.Items[i].ToString());
            try { Clipboard.SetText(sb.Length > 0 ? sb.ToString() : "（暂无记录）"); AddLog("记录已复制"); } catch { AddLog("复制失败，请稍后重试。"); }
        }

        void CopyUrl()
        {
            try { Clipboard.SetText(urlBox.Text); AddLog("画面地址已复制，去 OBS 添加浏览器来源粘贴即可"); } catch { AddLog("复制失败，请稍后重试。"); }
        }

        static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }
    }

    public class LoginForm : Form
    {
        readonly BiliSession session;
        readonly PictureBox pic;
        readonly Label status;
        readonly Button refresh;
        readonly System.Windows.Forms.Timer timer;
        string key;
        bool polling;

        public LoginForm(BiliSession s)
        {
            session = s;
            Text = "扫码登录B站";
            Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(340, 420);
            BackColor = Color.White;

            var tip = new Label { Text = "用哔哩哔哩手机 App 扫码并确认登录", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top, Height = 40 };
            pic = new PictureBox { Width = 280, Height = 280, Left = 30, Top = 44, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            status = new Label { Text = "正在获取二维码…", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Left = 10, Top = 330, Width = 320, Height = 30, ForeColor = Color.FromArgb(110, 98, 86) };
            refresh = new Button { Text = "刷新二维码", Left = 120, Top = 368, Width = 100, Height = 30, Visible = false, FlatStyle = FlatStyle.System };
            refresh.Click += (o, e) => Generate();
            Controls.AddRange(new Control[] { tip, pic, status, refresh });

            timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += (o, e) => Poll();
            Shown += (o, e) => Generate();
            FormClosed += (o, e) => timer.Stop();
        }

        void Generate()
        {
            refresh.Visible = false;
            status.Text = "正在获取二维码…";
            timer.Stop();
            Task.Run(() =>
            {
                try
                {
                    string url, k;
                    session.EnsureBuvid();
                    session.QrGenerate(out url, out k);
                    var qr = QrCode.Encode(url, 1);
                    BeginInvoke((Action)(() =>
                    {
                        key = k;
                        var old = pic.Image;
                        pic.Image = Render(qr, 8);
                        if (old != null) old.Dispose();
                        status.Text = "等待扫码…";
                        timer.Start();
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() => { status.Text = LiveClient.Describe(ex); refresh.Visible = true; }));
                }
            });
        }

        static Bitmap Render(QrCode q, int scale)
        {
            int border = 4, size = (q.Size + border * 2) * scale;
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                for (int y = 0; y < q.Size; y++)
                    for (int x = 0; x < q.Size; x++)
                        if (q.Get(x, y)) g.FillRectangle(Brushes.Black, (x + border) * scale, (y + border) * scale, scale, scale);
            }
            return bmp;
        }

        void Poll()
        {
            if (polling || key == null) return;
            polling = true;
            var k = key;
            Task.Run(() =>
            {
                int code = -1; string err = null;
                try
                {
                    code = session.QrPoll(k);
                    if (code == 0) session.RefreshNav();
                }
                catch (Exception ex) { err = LiveClient.Describe(ex); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        polling = false;
                        if (err != null) { status.Text = "网络波动，正在重试…"; return; }
                        if (code == 0) { timer.Stop(); status.Text = "登录成功"; DialogResult = DialogResult.OK; Close(); }
                        else if (code == 86090) status.Text = "已扫码，请在手机上确认登录";
                        else if (code == 86038) { timer.Stop(); status.Text = "二维码已过期"; refresh.Visible = true; }
                        else if (code == 86101) status.Text = "等待扫码…";
                        else status.Text = "登录状态：" + code;
                    }));
                }
                catch { }
            });
        }
    }

    public static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        public static int Main(string[] args)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) { try { SetProcessDPIAware(); } catch { } }
            if (args.Length > 0 && args[0] == "--self-test") return SelfTest.Run(args);

            bool created;
            using (var mutex = new Mutex(true, "Local\\DiceDareLive_1", out created))
            {
                if (!created)
                {
                    MessageBox.Show("摇骰子大冒险已经在运行，请从任务栏打开。", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => CrashLog.Write("界面", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashLog.Write("未处理异常：" + e.ExceptionObject);
                TaskScheduler.UnobservedTaskException += (s, e) => { CrashLog.Write("后台任务", e.Exception); e.SetObserved(); };
                try { Application.Run(new MainForm()); }
                catch (Exception ex)
                {
                    CrashLog.Write("启动", ex);
                    MessageBox.Show("启动失败：\n" + ex.Message + "\n详情已写入文件夹内的 error.log。", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
            return 0;
        }
    }
}
