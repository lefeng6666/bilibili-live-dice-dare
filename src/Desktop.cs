using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiceDare
{
    /// <summary>站酷快乐体 + 缺字回退。</summary>
    public static class CuteFont
    {
        static PrivateFontCollection pfc;
        static FontFamily fam, fallback, symbols;
        static byte[] cover;
        static IntPtr mem = IntPtr.Zero;
        static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();

        public static byte[] Res(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static void Init()
        {
            if (pfc != null) return;
            pfc = new PrivateFontCollection();
            cover = Res("zcool.cmap");
            var data = Res("zcool.ttf");
            if (data != null)
            {
                bool ok = false;
                try
                {
                    mem = Marshal.AllocCoTaskMem(data.Length);
                    Marshal.Copy(data, 0, mem, data.Length);
                    pfc.AddMemoryFont(mem, data.Length);
                    ok = pfc.Families.Length > 0;
                }
                catch { }
                if (!ok)
                {
                    try
                    {
                        var f = Path.Combine(Path.GetTempPath(), "DiceDare-zcool-" + AppInfo.Version + ".ttf");
                        if (!File.Exists(f)) File.WriteAllBytes(f, data);
                        pfc.AddFontFile(f);
                    }
                    catch (Exception ex) { CrashLog.Write("加载字体", ex); }
                }
            }
            fam = pfc.Families.Length > 0 ? pfc.Families[0] : null;
            if (Type.GetType("Mono.Runtime") != null)
            {
                // libgdiplus (Linux, used only for testing) cannot draw private fonts; use the installed copy if present
                var sys = Named("ZCOOL KuaiLe");
                if (sys != null) fam = sys;
            }
            foreach (var n in new[] { "Microsoft YaHei UI", "Microsoft YaHei", "微软雅黑", "Segoe UI Symbol", "Noto Sans CJK SC", "DejaVu Sans" })
            {
                fallback = Named(n);
                if (fallback != null) break;
            }
            if (fallback == null) fallback = FontFamily.GenericSansSerif;
            foreach (var n in new[] { "Segoe UI Emoji", "Segoe UI Symbol", "Noto Color Emoji", "DejaVu Sans" })
            {
                symbols = Named(n);
                if (symbols != null) break;
            }
            if (symbols == null) symbols = fallback;
            if (fam == null) { fam = fallback; cover = null; }
        }

        static FontFamily Named(string n)
        {
            try
            {
                var f = new FontFamily(n);
                if (string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase)) return f;
                f.Dispose();
            }
            catch { }
            return null;
        }

        public static FontFamily Family { get { Init(); return fam; } }

        public static bool Has(string element)
        {
            Init();
            if (cover == null || element.Length != 1) return false;
            int c = element[0];
            return (cover[c >> 3] & (1 << (c & 7))) != 0;
        }

        /// <summary>Symbols / emoji go to the symbol font; other missing characters to the CJK fallback.</summary>
        public static bool IsSymbol(string el)
        {
            if (el.Length == 0) return false;
            if (char.IsSurrogate(el[0])) return true;
            int c = el[0];
            return (c >= 0x2000 && c <= 0x2BFF) || (c >= 0xFE00 && c <= 0xFE0F);
        }

        public static Font For(string el, float px)
        {
            if (Has(el)) return Get(px, 0);
            return Get(px, IsSymbol(el) ? 2 : 1);
        }

        public static Font Get(float px, bool useFallback) { return Get(px, useFallback ? 1 : 0); }

        public static Font Get(float px, int kind)
        {
            Init();
            var key = kind + ":" + px.ToString("0.0", CultureInfo.InvariantCulture);
            Font f;
            if (!cache.TryGetValue(key, out f))
            {
                f = new Font(kind == 0 ? fam : kind == 2 ? symbols : fallback, px, FontStyle.Regular, GraphicsUnit.Pixel);
                cache[key] = f;
            }
            return f;
        }
    }

    public class Glyph
    {
        public string S;
        public Font F;
        public float W;
        public float X, Y;   // layout position (top-left)
    }

    /// <summary>把书画出来：与 OBS 网页画面同一套时间线和样式，用于桌面透明窗口。</summary>
    /// <summary>真心话大冒险的卡牌画面：与 OBS 网页画面同一套时间线和样式，用于桌面透明窗口。</summary>
    /// <summary>摇骰子大冒险画面：与 OBS 网页画面同一套时间线和样式（3D 骰子用矩阵投影绘制），用于桌面透明窗口。</summary>
    public class DiceRenderer
    {
        public const int W = 1000, H = 700;
        const int Sz = 170, BW = 520, BH = 420, PW = 170, PH = 170;

        static Color C(int rgb, int a = 255) { return Color.FromArgb(a, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        static readonly Color Pink = C(0xff8fb8), PinkDeep = C(0xff5d98), PinkSoft = C(0xffd6e7), Lav = C(0xc9b6ff), LavSoft = C(0xece5ff),
            Mint = C(0xa8ead5), Butter = C(0xffe7a0), Cream = C(0xfffaf2), Plum = C(0x6b4a6e), PlumSoft = C(0xa0809f), Ink = C(0x5a3560);
        static readonly Color[] Confetti = { C(0xff8fb8), C(0xc9b6ff), C(0x8fdcc3), C(0xffd36b), C(0xff5d98), C(0x7ec2ff) };
        static readonly int[][] TC = { new[] { 0x8fdcc3, 0x3fb48d, 0xdcf7ee }, new[] { 0x7ec2ff, 0x3f8fe6, 0xd6ecff }, new[] { 0xb9a6ff, 0x7a5bc7, 0xece5ff }, new[] { 0xff8fb8, 0xff5d98, 0xffd6e7 }, new[] { 0xffa98a, 0xf0703f, 0xffe3d8 }, new[] { 0xc38bff, 0x9b4be0, 0xf0e2ff } };
        static readonly string[] Says = { "冲鸭！", "加油加油", "期待！", "书书看着呢", "好耶～", "要认真哦" };
        static readonly StringFormat Typo = MakeTypo();

        static StringFormat MakeTypo()
        {
            var f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return f;
        }

        // cube faces: value, normal, u (right), v (down) — same layout as the web page (1 front, 6 back, 3 right, 4 left, 2 top, 5 bottom)
        static readonly int[] FaceVal = { 1, 6, 3, 4, 2, 5 };
        static readonly double[][] FaceN = { new double[] { 0, 0, 1 }, new double[] { 0, 0, -1 }, new double[] { 1, 0, 0 }, new double[] { -1, 0, 0 }, new double[] { 0, -1, 0 }, new double[] { 0, 1, 0 } };
        static readonly double[][] FaceU = { new double[] { 1, 0, 0 }, new double[] { -1, 0, 0 }, new double[] { 0, 0, -1 }, new double[] { 0, 0, 1 }, new double[] { 1, 0, 0 }, new double[] { 1, 0, 0 } };
        static readonly double[][] FaceV = { new double[] { 0, 1, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 }, new double[] { 0, 0, -1 } };
        static readonly Dictionary<int, double[]> Target = new Dictionary<int, double[]> { { 1, new double[] { 0, 0 } }, { 6, new double[] { 0, 180 } }, { 3, new double[] { 0, -90 } }, { 4, new double[] { 0, 90 } }, { 2, new double[] { -90, 0 } }, { 5, new double[] { 90, 0 } } };
        static readonly double[][][] Pips = {
            new double[0][],
            new[] { new[] { .28, .28 }, new[] { .72, .72 } },
            new[] { new[] { .26, .26 }, new[] { .5, .5 }, new[] { .74, .74 } },
            new[] { new[] { .28, .28 }, new[] { .72, .28 }, new[] { .28, .72 }, new[] { .72, .72 } },
            new[] { new[] { .26, .26 }, new[] { .74, .26 }, new[] { .5, .5 }, new[] { .26, .74 }, new[] { .74, .74 } },
            new[] { new[] { .28, .24 }, new[] { .72, .24 }, new[] { .28, .5 }, new[] { .72, .5 }, new[] { .28, .76 }, new[] { .72, .76 } } };

        readonly Bitmap[] faces = new Bitmap[7];
        Bitmap front, cardLayer;
        string shownId, say = "冲鸭！", tier = "";
        int face = 1, spinX = 3, spinY = 2;
        List<Glyph> q = new List<Glyph>();
        float qPx;
        double idleSince = -1;
        float hintAlpha, queueAlpha;
        readonly Part[] parts = new Part[36];
        readonly Graphics measurer = Graphics.FromImage(new Bitmap(4, 4));

        class Part { public int Shape; public Color Col; public float Vx, Vy, S, R, D; }

        public DiceRenderer()
        {
            measurer.TextRenderingHint = TextRenderingHint.AntiAlias;
            for (int i = 0; i < parts.Length; i++) parts[i] = new Part();
            Seed(7);
        }

        // ---------------- math ----------------
        static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }
        static double Ease(double t) { t = Clamp(t, 0, 1); return t < .5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2; }
        static double Smooth(double t) { t = Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
        static double BackOut(double t) { t = Clamp(t, 0, 1); const double c = 1.9; return 1 + (c + 1) * Math.Pow(t - 1, 3) + c * Math.Pow(t - 1, 2); }
        static double Seg(double t, double a, double b) { return Clamp((t - a) / (b - a), 0, 1); }

        static object Get(IDictionary<string, object> s, string k) { object v; return s != null && s.TryGetValue(k, out v) ? v : null; }
        static bool B(IDictionary<string, object> s, string k) { var v = Get(s, k); return v is bool && (bool)v; }
        static long L(IDictionary<string, object> s, string k) { var v = Get(s, k); try { return v == null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return 0; } }
        static string S(IDictionary<string, object> s, string k) { var v = Get(s, k); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }

        // ---------------- shapes ----------------
        public static GraphicsPath Round(float x, float y, float w, float h, float tl, float tr, float br, float bl)
        {
            var p = new GraphicsPath();
            if (tl > 0) p.AddArc(x, y, tl * 2, tl * 2, 180, 90); else p.AddLine(x, y, x, y);
            if (tr > 0) p.AddArc(x + w - tr * 2, y, tr * 2, tr * 2, 270, 90); else p.AddLine(x + w, y, x + w, y);
            if (br > 0) p.AddArc(x + w - br * 2, y + h - br * 2, br * 2, br * 2, 0, 90); else p.AddLine(x + w, y + h, x + w, y + h);
            if (bl > 0) p.AddArc(x, y + h - bl * 2, bl * 2, bl * 2, 90, 90); else p.AddLine(x, y + h, x, y + h);
            p.CloseFigure();
            return p;
        }

        static GraphicsPath Round(float x, float y, float w, float h, float r) { return Round(x, y, w, h, r, r, r, r); }

        public static GraphicsPath Heart(float cx, float cy, float s)
        {
            var p = new GraphicsPath();
            Func<float, float, PointF> P = (a, b) => new PointF(cx + a * s, cy + b * s);
            p.AddBezier(P(0, .38f), P(-.58f, 0), P(-.34f, -.52f), P(0, -.18f));
            p.AddBezier(P(0, -.18f), P(.34f, -.52f), P(.58f, 0), P(0, .38f));
            p.CloseFigure();
            return p;
        }

        public static GraphicsPath Star(float cx, float cy, float s)
        {
            var pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double r = (i % 2 == 0 ? s / 2 : s / 2 * .45), a = -Math.PI / 2 + i * Math.PI / 5;
                pts[i] = new PointF(cx + (float)(Math.Cos(a) * r), cy + (float)(Math.Sin(a) * r));
            }
            var p = new GraphicsPath();
            p.AddPolygon(pts);
            return p;
        }

        public static GraphicsPath Sparkle(float cx, float cy, float s)
        {
            float r = s / 2, k = r * .2f;
            var p = new GraphicsPath();
            p.AddBezier(cx, cy - r, cx + k * .4f, cy - k, cx + k, cy - k * .4f, cx + r, cy);
            p.AddBezier(cx + r, cy, cx + k, cy + k * .4f, cx + k * .4f, cy + k, cx, cy + r);
            p.AddBezier(cx, cy + r, cx - k * .4f, cy + k, cx - k, cy + k * .4f, cx - r, cy);
            p.AddBezier(cx - r, cy, cx - k, cy - k * .4f, cx - k * .4f, cy - k, cx, cy - r);
            p.CloseFigure();
            return p;
        }

        public static GraphicsPath Flower(float cx, float cy, float s)
        {
            var p = new GraphicsPath();
            float r = s / 2, pr = r * .42f;
            for (int i = 0; i < 5; i++)
            {
                double a = -Math.PI / 2 + i * 2 * Math.PI / 5;
                float px = cx + (float)(Math.Cos(a) * r * .55), py = cy + (float)(Math.Sin(a) * r * .55);
                p.AddEllipse(px - pr, py - pr, pr * 2, pr * 2);
            }
            p.FillMode = FillMode.Winding;
            return p;
        }

        static GraphicsPath ShapePath(int kind, float cx, float cy, float s)
        {
            switch (kind % 4)
            {
                case 0: return Heart(cx, cy, s);
                case 1: return Star(cx, cy, s);
                case 2: return Sparkle(cx, cy, s);
                default: return Flower(cx, cy, s);
            }
        }

        static PointF Q(float x, float y, float ox, float oy, float k) { return new PointF(ox + x * k, oy + y * k); }

        static void AddQuad(GraphicsPath p, float ox, float oy, float k, float x0, float y0, float qx, float qy, float x1, float y1)
        {
            p.AddBezier(Q(x0, y0, ox, oy, k), Q(x0 + 2f / 3 * (qx - x0), y0 + 2f / 3 * (qy - y0), ox, oy, k),
                        Q(x1 + 2f / 3 * (qx - x1), y1 + 2f / 3 * (qy - y1), ox, oy, k), Q(x1, y1, ox, oy, k));
        }

        /// <summary>书灵「书书」：头顶星星的麻薯团子（原创）。viewBox 120×110，按宽度缩放。</summary>
        public static void Mochi(Graphics g, float x, float y, float w)
        {
            float k = w / 120f;
            using (var star = new GraphicsPath())
            {
                float[] sp = { 60, 3, 64.6f, 12.4f, 75, 13.9f, 67.5f, 21.2f, 69.3f, 31.5f, 60, 26.6f, 50.7f, 31.5f, 52.5f, 21.2f, 45, 13.9f, 55.4f, 12.4f };
                var pts = new PointF[10];
                for (int i = 0; i < 10; i++) pts[i] = Q(sp[i * 2], sp[i * 2 + 1], x, y, k);
                star.AddPolygon(pts);
                using (var b = new SolidBrush(C(0xffe27a))) g.FillPath(b, star);
                using (var pen = new Pen(C(0xf5a623), 2 * k) { LineJoin = LineJoin.Round }) g.DrawPath(pen, star);
            }
            using (var stem = new GraphicsPath())
            {
                AddQuad(stem, x, y, k, 60, 31, 57, 36, 60, 42);
                using (var pen = new Pen(C(0xf5a623), 2.5f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawPath(pen, stem);
            }
            using (var body = new GraphicsPath())
            {
                body.AddBezier(Q(14, 76, x, y, k), Q(14, 54, x, y, k), Q(34, 40, x, y, k), Q(60, 40, x, y, k));
                body.AddBezier(Q(60, 40, x, y, k), Q(86, 40, x, y, k), Q(106, 54, x, y, k), Q(106, 76, x, y, k));
                body.AddBezier(Q(106, 76, x, y, k), Q(106, 98, x, y, k), Q(86, 106, x, y, k), Q(60, 106, x, y, k));
                body.AddBezier(Q(60, 106, x, y, k), Q(34, 106, x, y, k), Q(14, 98, x, y, k), Q(14, 76, x, y, k));
                body.CloseFigure();
                using (var b = new SolidBrush(C(0xfffaf5))) g.FillPath(b, body);
                using (var pen = new Pen(C(0xf3a9c6), 3.5f * k)) g.DrawPath(pen, body);
            }
            using (var blush = new SolidBrush(C(0xffb0c9)))
            {
                g.FillEllipse(blush, x + 23 * k, y + 77.5f * k, 16 * k, 9 * k);
                g.FillEllipse(blush, x + 81 * k, y + 77.5f * k, 16 * k, 9 * k);
            }
            using (var pen = new Pen(C(0x5b3b5e), 4 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                using (var e1 = new GraphicsPath()) { AddQuad(e1, x, y, k, 36, 70, 42, 62, 48, 70); g.DrawPath(pen, e1); }
                using (var e2 = new GraphicsPath()) { AddQuad(e2, x, y, k, 72, 70, 78, 62, 84, 70); g.DrawPath(pen, e2); }
                pen.Width = 3 * k;
                using (var m = new GraphicsPath())
                {
                    AddQuad(m, x, y, k, 53, 81, 56.5f, 85.5f, 60, 81);
                    AddQuad(m, x, y, k, 60, 81, 63.5f, 85.5f, 67, 81);
                    g.DrawPath(pen, m);
                }
            }
            using (var b = new SolidBrush(C(0xfffaf5)))
            using (var pen = new Pen(C(0xf3a9c6), 3 * k))
            {
                g.FillEllipse(b, x + 29 * k, y + 96.5f * k, 18 * k, 11 * k); g.DrawEllipse(pen, x + 29 * k, y + 96.5f * k, 18 * k, 11 * k);
                g.FillEllipse(b, x + 73 * k, y + 96.5f * k, 18 * k, 11 * k); g.DrawEllipse(pen, x + 73 * k, y + 96.5f * k, 18 * k, 11 * k);
            }
        }

        // ---------------- text ----------------
        public List<Glyph> Shape(string text, float px)
        {
            var list = new List<Glyph>();
            var e = StringInfo.GetTextElementEnumerator(text ?? "");
            while (e.MoveNext())
            {
                var el = (string)e.Current;
                if (el == "\r" || el == "\n") continue;
                var f = CuteFont.For(el, px);
                float w;
                if (el == " " || el == " ") w = px * .32f;
                else w = measurer.MeasureString(el, f, PointF.Empty, Typo).Width;
                if (w <= 0) w = px * .5f;
                list.Add(new Glyph { S = el, F = f, W = w });
            }
            return list;
        }

        static float Width(List<Glyph> gl) { float w = 0; foreach (var x in gl) w += x.W; return w; }

        void DrawRun(Graphics g, List<Glyph> gl, float x, float y, Brush b)
        {
            foreach (var c in gl) { g.DrawString(c.S, c.F, b, x, y, Typo); x += c.W; }
        }

        void Text(Graphics g, string s, float px, float cx, float y, Color col, float spacing = 0)
        {
            var gl = Shape(s, px);
            float w = Width(gl) + spacing * Math.Max(0, gl.Count - 1);
            float x = cx - w / 2;
            using (var b = new SolidBrush(col))
                foreach (var c in gl) { g.DrawString(c.S, c.F, b, x, y, Typo); x += c.W + spacing; }
        }

        /// <summary>Rounded pill with border; returns its rectangle. centerX/top in current coords.</summary>
        RectangleF Pill(Graphics g, List<Glyph> gl, float px, float cx, float top, float padX, float padY, Color text, Color fill, Color border, float borderW, Color shadow, float shadowY)
        {
            float w = Width(gl) + padX * 2, h = px * 1.25f + padY * 2;
            var r = new RectangleF(cx - w / 2, top, w, h);
            if (shadowY > 0) using (var p = Round(r.X, r.Y + shadowY, r.Width, r.Height, h / 2)) using (var b = new SolidBrush(shadow)) g.FillPath(b, p);
            using (var p = Round(r.X, r.Y, r.Width, r.Height, h / 2))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (borderW > 0) using (var pen = new Pen(border, borderW)) g.DrawPath(pen, p);
            }
            using (var b = new SolidBrush(text)) DrawRun(g, gl, r.X + padX, r.Y + padY + px * .08f, b);
            return r;
        }

        // ---------------- static faces ----------------
        static Bitmap NewFace() { return new Bitmap(BW, BH, PixelFormat.Format32bppArgb); }

        static Graphics Gfx(Bitmap b)
        {
            var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            return g;
        }

        static void Paper(Graphics g, bool right)
        {
            using (var path = right ? Round(0, 0, PW, PH, 0, 22, 22, 0) : Round(0, 0, PW, PH, 22, 0, 0, 22))
            {
                using (var b = new LinearGradientBrush(new RectangleF(0, 0, PW, PH), C(0xfffdf8), Cream, 90f)) g.FillPath(b, path);
                var old = g.Clip;
                g.SetClip(path);
                using (var dot = new SolidBrush(Color.FromArgb(97, Lav)))
                    for (int y = 13; y < PH; y += 26) for (int x = 13; x < PW; x += 26) g.FillEllipse(dot, x - 1.8f, y - 1.8f, 3.6f, 3.6f);
                var sr = right ? new RectangleF(0, 0, 26, PH) : new RectangleF(PW - 26, 0, 26, PH);
                using (var b = new LinearGradientBrush(new RectangleF(sr.X - 1, 0, sr.Width + 2, PH), right ? Color.FromArgb(120, 200, 140, 180) : Color.FromArgb(0, 200, 140, 180), right ? Color.FromArgb(0, 200, 140, 180) : Color.FromArgb(120, 200, 140, 180), 0f))
                    g.FillRectangle(b, sr);
                g.Clip = old;
            }
        }

        static void Tape(Graphics g, float cx, float cy, float angle, Color col)
        {
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(angle);
            var r = new RectangleF(-55, -15, 110, 30);
            using (var p = Round(r.X, r.Y, r.Width, r.Height, 3))
            {
                using (var b = new SolidBrush(Color.FromArgb(217, col))) g.FillPath(b, p);
                var old = g.Clip; g.SetClip(p);
                using (var stripe = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
                    for (float x = -80; x < 80; x += 14)
                        g.FillPolygon(stripe, new[] { new PointF(x, 15), new PointF(x + 7, 15), new PointF(x + 37, -15), new PointF(x + 30, -15) });
                g.Clip = old;
            }
            g.Restore(st);
        }


        void Seed(int seed)
        {
            long x = Math.Abs((long)seed) % 233280;
            Func<double> rnd = () => { x = (x * 9301 + 49297) % 233280; return x / 233280.0; };
            foreach (var p in parts)
            {
                p.Shape = (int)(rnd() * 4);
                p.Col = Confetti[(int)(rnd() * Confetti.Length)];
                double a = -Math.PI / 2 + (rnd() - .5) * 2.4, sp = 380 + rnd() * 420;
                p.Vx = (float)(Math.Cos(a) * sp); p.Vy = (float)(Math.Sin(a) * sp);
                p.S = (float)(.7 + rnd() * .9); p.R = (float)((rnd() - .5) * 540); p.D = (float)(rnd() * .25);
            }
        }



        static void DrawBitmap(Graphics g, Bitmap bmp, RectangleF r, ImageAttributes ia)
        {
            var pts = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom) };
            using (var m = g.Transform) m.TransformPoints(pts);
            var saved = g.Transform;
            g.ResetTransform();
            if (ia != null) g.DrawImage(bmp, pts, new RectangleF(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel, ia);
            else g.DrawImage(bmp, pts);
            g.Transform = saved;
            saved.Dispose();
        }


        // ---------------- die faces ----------------
        Bitmap Face(int v)
        {
            var b = new Bitmap(Sz, Sz, PixelFormat.Format32bppArgb);
            using (var g = Gfx(b))
            using (var path = Round(1, 1, Sz - 2, Sz - 2, Sz * .24f))
            {
                using (var br = new PathGradientBrush(path) { CenterPoint = new PointF(Sz * .3f, Sz * .25f), CenterColor = Color.White, SurroundColors = new[] { C(0xffd3e5) } })
                    g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(140, 255, 143, 184), 6)) g.DrawPath(pen, path);
                if (v == 1)
                {
                    using (var h = Heart(Sz / 2f, Sz / 2f + 2, 74)) using (var br = new SolidBrush(PinkDeep)) g.FillPath(br, h);
                }
                else
                {
                    foreach (var p in Pips[v - 1])
                    {
                        float cx = (float)(p[0] * Sz), cy = (float)(p[1] * Sz);
                        using (var pp = new GraphicsPath())
                        {
                            pp.AddEllipse(cx - 15, cy - 15, 30, 30);
                            using (var br = new PathGradientBrush(pp) { CenterPoint = new PointF(cx - 4, cy - 5), CenterColor = v == 4 ? C(0xff9cc0) : C(0x8a6a8d), SurroundColors = new[] { v == 4 ? PinkDeep : C(0x5b3b5e) } })
                                g.FillPath(br, pp);
                        }
                    }
                }
            }
            return b;
        }

        static double[] Mul(double[,] m, double[] p)
        {
            return new[] { m[0, 0] * p[0] + m[0, 1] * p[1] + m[0, 2] * p[2], m[1, 0] * p[0] + m[1, 1] * p[1] + m[1, 2] * p[2], m[2, 0] * p[0] + m[2, 1] * p[1] + m[2, 2] * p[2] };
        }

        static double[,] MM(double[,] a, double[,] b)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
            return r;
        }

        static double[,] RX(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { 1, 0, 0 }, { 0, c, -s }, { 0, s, c } }; }
        static double[,] RY(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { c, 0, s }, { 0, 1, 0 }, { -s, 0, c } }; }

        /// <summary>Draws the die centred at (cx, cy) with CSS-equivalent rotation rotateX(-18) rotateY(24) rotateX(ax) rotateY(ay) and perspective 900.</summary>
        void DrawDie(Graphics g, float cx, float cy, float scale, double ax, double ay, float opacity)
        {
            if (opacity < .01) return;
            var M = MM(MM(RX(-18), RY(24)), MM(RX(ax), RY(ay)));
            const double P = 900, h = Sz / 2.0;
            var order = new List<KeyValuePair<double, int>>();
            for (int f = 0; f < 6; f++)
            {
                var n = Mul(M, FaceN[f]);
                if (n[2] > 0.02) order.Add(new KeyValuePair<double, int>(n[2], f));
            }
            order.Sort((a, b) => a.Key.CompareTo(b.Key));
            Func<double[], PointF> proj = p => { double k = P / (P - p[2]); return new PointF(cx + (float)(p[0] * k * scale), cy + (float)(p[1] * k * scale)); };
            foreach (var kv in order)
            {
                int f = kv.Value;
                double[] n = FaceN[f], u = FaceU[f], v = FaceV[f];
                Func<double, double, double[]> corner = (su, sv) => Mul(M, new[] { h * n[0] + su * h * u[0] + sv * h * v[0], h * n[1] + su * h * u[1] + sv * h * v[1], h * n[2] + su * h * u[2] + sv * h * v[2] });
                var pts = new[] { proj(corner(-1, -1)), proj(corner(1, -1)), proj(corner(-1, 1)) };
                float shade = (float)(.72 + .28 * kv.Key);
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix(new[] {
                        new float[] { shade, 0, 0, 0, 0 }, new float[] { 0, shade, 0, 0, 0 }, new float[] { 0, 0, shade, 0, 0 },
                        new float[] { 0, 0, 0, opacity, 0 }, new float[] { 0, 0, 0, 0, 1 } }));
                    var saved = g.Transform;
                    using (var m = g.Transform) m.TransformPoints(pts);
                    g.ResetTransform();
                    g.DrawImage(faces[FaceVal[f]], pts, new RectangleF(0, 0, Sz, Sz), GraphicsUnit.Pixel, ia);
                    g.Transform = saved;
                    saved.Dispose();
                }
            }
        }

        // ---------------- card ----------------
        void BuildCard(string user, string source, string gift, string text)
        {
            var c = TC[face - 1];
            Color K = C(c[0]), KD = C(c[1]), KS = C(c[2]);
            if (front == null) front = new Bitmap(BW, BH, PixelFormat.Format32bppArgb);
            using (var g = Gfx(front))
            {
                g.Clear(Color.Transparent);
                using (var path = Round(3, 3, BW - 6, BH - 6, 28))
                {
                    using (var br = new LinearGradientBrush(new RectangleF(0, 0, BW, BH), C(0xfffdf8), Cream, 90f)) g.FillPath(br, path);
                    g.SetClip(path);
                    using (var dot = new SolidBrush(Color.FromArgb(90, Lav)))
                        for (int y = 12; y < BH; y += 24) for (int x = 12; x < BW; x += 24) g.FillEllipse(dot, x - 1.6f, y - 1.6f, 3.2f, 3.2f);
                    g.ResetClip();
                    using (var pen = new Pen(K, 6)) g.DrawPath(pen, path);
                }
                var bt = Shape(face + " 点 · " + tier, 30);
                float bw = Width(bt) + 52, bh = 30 * 1.25f + 12, bx = BW / 2f - bw / 2, by = 22;
                using (var sh = Round(bx, by + 4, bw, bh, bh / 2)) using (var br = new SolidBrush(KS)) g.FillPath(br, sh);
                using (var p = Round(bx, by, bw, bh, bh / 2)) using (var br = new SolidBrush(KD)) g.FillPath(br, p);
                using (var wbr = new SolidBrush(Color.White)) DrawRun(g, bt, bx + 26, by + 6 + 30 * .08f, wbr);
                var who = user.Length > 0 ? "@" + user + (gift.Length > 0 ? " 送出「" + gift + "」" : source == "弹幕" ? " 摇了骰子" : "") : (source == "测试" ? "主播试摇" : "有人摇了骰子");
                var wg = Shape(who, 23);
                float ww = 0; int cut = wg.Count;
                for (int i = 0; i < wg.Count; i++) { if (ww + wg[i].W > 410) { cut = i; break; } ww += wg[i].W; }
                if (cut < wg.Count) { wg = wg.GetRange(0, Math.Max(1, cut - 1)); wg.AddRange(Shape("…", 23)); }
                Pill(g, wg, 23, BW / 2f, 90, 16, 4, C(0x7a5bc7), LavSoft, Color.Empty, 0, Color.Empty, 0);
                var tg = Shape("请主播完成挑战", 22);
                float tw = Width(tg) + 30, tx = BW / 2f - tw / 2, ty = BH - 52 - 22 * 1.2f;
                using (var br = new SolidBrush(KD))
                {
                    DrawRun(g, tg, tx, ty, br);
                    using (var st = Star(tx + Width(tg) + 18, ty + 13, 20)) g.FillPath(br, st);
                }
            }
            int n = new StringInfo(text).LengthInTextElements;
            int lines = n <= 9 ? 1 : n <= 18 ? 2 : n <= 30 ? 3 : 4;
            int per = (int)Math.Ceiling(n / (double)lines);
            qPx = Math.Min(54, (float)Math.Floor(430.0 / Math.Max(1, per)));
            q = Shape(text, qPx);
            var rows = new List<List<Glyph>>();
            for (int r = 0; r * per < q.Count; r++) rows.Add(q.GetRange(r * per, Math.Min(per, q.Count - r * per)));
            const string noStart = "，。！？、；：”’）》」』…～,.!?;:)";
            for (int r = 1; r < rows.Count; r++)
                while (rows[r].Count > 0 && noStart.IndexOf(rows[r][0].S, StringComparison.Ordinal) >= 0) { rows[r - 1].Add(rows[r][0]); rows[r].RemoveAt(0); }
            rows.RemoveAll(x => x.Count == 0);
            float lh = qPx * 1.45f, top = 138 + (BH - 104 - 138 - rows.Count * lh) / 2;
            for (int r = 0; r < rows.Count; r++)
            {
                float x = BW / 2f - Width(rows[r]) / 2;
                foreach (var ch in rows[r]) { ch.X = x; ch.Y = top + r * lh; x += ch.W; }
            }
        }

        void Load(IDictionary<string, object> s)
        {
            shownId = S(s, "id");
            face = (int)Math.Max(1, Math.Min(6, L(s, "face")));
            tier = S(s, "tier");
            say = Says[(face + shownId.Length) % Says.Length];
            BuildCard(S(s, "user"), S(s, "source"), S(s, "gift"), S(s, "text"));
            long idn; long.TryParse(shownId, out idn);
            Seed((int)((idn == 0 ? 7 : idn) * 31 + face));
            long x = Math.Abs((long)((idn == 0 ? 7 : idn) * 977 + face)) % 233280;
            Func<double> rnd = () => { x = (x * 9301 + 49297) % 233280; return x / 233280.0; };
            spinX = 2 + (int)(rnd() * 2); spinY = 2 + (int)(rnd() * 2); if (rnd() < .5) spinY = -spinY;
        }

        public void Render(Graphics g, IDictionary<string, object> s, double now, bool editFrame)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (faces[1] == null) for (int v = 1; v <= 6; v++) faces[v] = Face(v);

            if (editFrame)
            {
                using (var p = Round(4, 4, W - 8, H - 8, 26))
                {
                    using (var b = new SolidBrush(Color.FromArgb(34, 255, 255, 255))) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(200, Pink), 3) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p);
                }
                Pill(g, Shape("拖动移动 · 滚轮缩放 · 锁定后鼠标穿透", 20), 20, W / 2f, 572, 16, 5, Plum, Color.FromArgb(235, 255, 255, 255), Pink, 2, Color.Empty, 0);
            }

            bool active = B(s, "active"), idle = B(s, "idleDice");
            double dieO = 0, dx = 0, dy = 0, ds = 1, ax = 0, ay = 0, shadowS = 1, shadowY = 0, cardO = 0, cardX = 0, charT = -1, cntO = 0, peekP = 0, confT = -1, bar = 1, glowO = 0, titleO = 0, t = 0, D = 25000, cntScale = 1;
            if (active)
            {
                if (S(s, "id") != shownId) Load(s);
                t = L(s, "elapsed"); D = Math.Max(8000, L(s, "duration"));
                dieO = idle ? 1 : Smooth(Seg(t, 0, 300));
                var tg = Target[face];
                double hop = Seg(t, 0, 300), e = 1 - Math.Pow(1 - Seg(t, 300, 2300), 3);
                ax = tg[0] + 360 * spinX * (1 - e); ay = tg[1] + 360 * spinY * (1 - e);
                double y = -14 * Math.Sin(hop * Math.PI);
                if (t >= 300)
                {
                    double a = Seg(t, 300, 1350), b = Seg(t, 1350, 1850), c = Seg(t, 1850, 2150);
                    y = t < 1350 ? -210 * Math.Sin(a * Math.PI) : t < 1850 ? -60 * Math.Sin(b * Math.PI) : -16 * Math.Sin(c * Math.PI);
                }
                double land = Math.Max(0, Math.Sin(Seg(t, 1350, 1500) * Math.PI)) + .5 * Math.Max(0, Math.Sin(Seg(t, 1850, 1950) * Math.PI));
                ds = 1 + .06 * land; dy = y; shadowS = 1 + y / 420;
                glowO = Smooth(Seg(t, 2250, 2500)) * (1 - Smooth(Seg(t, 2900, 3300)));
                cntO = Smooth(Seg(t, 2300, 2550)) * (1 - Smooth(Seg(t, D - 900, D - 400)));
                cntScale = 1 + .2 * Math.Sin(Seg(t, 2300, 2700) * Math.PI);
                double mv = Ease(Seg(t, 2800, 3500));
                dx = -285 * mv; dy += 40 * mv; ds *= 1 - .25 * mv; shadowY = 40 * mv;
                cardO = Smooth(Seg(t, 2900, 3400)); cardX = 120 * (1 - (1 - Math.Pow(1 - Seg(t, 2900, 3500), 3)));
                charT = t - 3500; confT = (t - 2350) / 1000;
                peekP = BackOut(Seg(t, 3900, 4400)) * (1 - Smooth(Seg(t, D - 1100, D - 600)));
                bar = 1 - Seg(t, 3500, D - 900);
                double outp = Smooth(Seg(t, D - 900, D - 250));
                cardO *= 1 - outp;
                double back = Ease(Seg(t, D - 700, D));
                dx *= 1 - back; ds = ds + (1 - ds) * back; shadowY *= 1 - back;
                if (!idle) dieO *= 1 - outp;
                idleSince = -1;
            }
            else
            {
                shownId = null;
                if (idle)
                {
                    if (idleSince < 0) idleSince = now;
                    dieO = Smooth((now - idleSince) / 500); titleO = dieO;
                    dy = Math.Sin(now / 700) * 8; ax = Math.Sin(now / 2300) * 12; ay = now / 40 % 360; shadowS = 1 + dy / 420;
                }
                else idleSince = -1;
            }

            // title (idle)
            if (titleO > .01) PillAlpha(g, Shape("摇骰子大冒险", 28), 28, 22, 24, 6, (float)titleO, PinkDeep);
            // shadow + glow + die
            if (dieO > .01)
            {
                float sw = (float)(220 * Clamp(shadowS, .4, 1.2) * ds), shh = (float)(34 * Clamp(shadowS, .4, 1.2) * ds);
                float scx = (float)(500 + dx), scy = (float)(422 + shadowY);
                using (var sp = new GraphicsPath())
                {
                    sp.AddEllipse(scx - sw / 2, scy - shh / 2, sw, shh);
                    using (var pb = new PathGradientBrush(sp) { CenterColor = Color.FromArgb((int)(97 * dieO), 120, 60, 110), SurroundColors = new[] { Color.FromArgb(0, 120, 60, 110) } }) g.FillPath(pb, sp);
                }
                if (glowO > .01)
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(375, 175, 250, 250);
                        using (var pb = new PathGradientBrush(gp) { CenterColor = Color.FromArgb((int)(166 * glowO * dieO), 255, 224, 102), SurroundColors = new[] { Color.FromArgb(0, 255, 224, 102) } }) g.FillPath(pb, gp);
                    }
                DrawDie(g, (float)(500 + dx), (float)(300 + dy), (float)ds, ax, ay, (float)dieO);
            }

            // card
            if (cardO > .01 && front != null)
            {
                if (cardLayer == null) cardLayer = new Bitmap(BW + 40, BH + 40, PixelFormat.Format32bppPArgb);
                using (var lg = Graphics.FromImage(cardLayer))
                {
                    lg.Clear(Color.Transparent);
                    lg.SmoothingMode = SmoothingMode.AntiAlias;
                    lg.TextRenderingHint = TextRenderingHint.AntiAlias;
                    lg.TranslateTransform(20, 20);
                    using (var sh = Round(4, 10, BW - 8, BH - 4, 30)) using (var b = new SolidBrush(Color.FromArgb(70, 120, 60, 110))) lg.FillPath(b, sh);
                    lg.DrawImage(front, 0, 0, BW, BH);
                    DrawQuestion(lg, charT);
                    var c = TC[face - 1];
                    using (var tr = Round(44, BH - 40, BW - 88, 14, 7)) using (var b = new SolidBrush(C(c[2]))) lg.FillPath(b, tr);
                    float fw = (float)((BW - 88) * Clamp(bar, 0, 1));
                    if (fw > 2) using (var fr = Round(44, BH - 40, fw, 14, 7)) using (var b = new SolidBrush(C(c[1]))) lg.FillPath(b, fr);
                }
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = (float)cardO });
                    DrawBitmap(g, cardLayer, new RectangleF((float)(330 + cardX - 20), 140 - 20, BW + 40, BH + 40), ia);
                }
            }

            // counter
            if (cntO > 0.01)
            {
                var st = g.Save();
                g.TranslateTransform(W / 2f, 46);
                g.ScaleTransform((float)cntScale, (float)cntScale);
                var pre = Shape("摇出 ", 32); var num = Shape(face.ToString(CultureInfo.InvariantCulture), 42); var post = Shape(" 点 · " + tier, 32);
                float w = Width(pre) + Width(num) + Width(post) + 60, hh = 56;
                int a = (int)(255 * cntO);
                using (var p = Round(-w / 2, -hh / 2 + 5, w, hh, hh / 2)) using (var b = new SolidBrush(Color.FromArgb(a, PinkSoft))) g.FillPath(b, p);
                using (var p = Round(-w / 2, -hh / 2, w, hh, hh / 2))
                {
                    using (var b = new SolidBrush(Color.FromArgb(a, 255, 255, 255))) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(a, Pink), 3)) g.DrawPath(pen, p);
                }
                using (var b = new SolidBrush(Color.FromArgb(a, PinkDeep)))
                {
                    float x = -w / 2 + 30;
                    DrawRun(g, pre, x, -20, b); x += Width(pre);
                    DrawRun(g, num, x, -27, b); x += Width(num);
                    DrawRun(g, post, x, -20, b);
                }
                g.Restore(st);
            }

            // confetti
            int many = face >= 6 ? 36 : face >= 4 ? 28 : 20;
            if (active && confT >= 0 && confT <= 2.6)
            {
                for (int i = 0; i < many; i++)
                {
                    var p = parts[i];
                    double tt = Math.Max(0, confT - p.D);
                    if (tt <= 0) continue;
                    double op = (1 - Smooth((tt - 1.5) / .8)) * dieO;
                    if (op < .02) continue;
                    float x = (float)(500 + p.Vx * tt), y = (float)(280 + p.Vy * tt + 520 * tt * tt);
                    var st = g.Save();
                    g.TranslateTransform(x + 13, y + 13);
                    g.RotateTransform((float)(p.R * tt));
                    using (var path = ShapePath(p.Shape, 0, 0, 24 * p.S))
                    {
                        using (var wb = new Pen(Color.FromArgb((int)(200 * op), 255, 255, 255), 3) { LineJoin = LineJoin.Round }) g.DrawPath(wb, path);
                        using (var b = new SolidBrush(Color.FromArgb((int)(255 * op), p.Col))) g.FillPath(b, path);
                    }
                    g.Restore(st);
                }
            }

            // idle floating hearts
            if (!active && idle && dieO > .02)
            {
                for (int i = 0; i < 7; i++)
                {
                    double sp = .07 + (i % 3) * .02, ph = (now / 1000 * sp + i / 7.0) % 1;
                    float fx = (float)(150 + i * 115 + (i % 3) * 20 + Math.Sin(ph * Math.PI * 4 + i) * 14 + 13), fy = (float)(600 - ph * 560 + 13);
                    int a = (int)(255 * dieO * .75 * Math.Sin(ph * Math.PI));
                    if (a < 4) continue;
                    using (var path = i % 2 == 1 ? Heart(fx, fy, 20) : Sparkle(fx, fy, 20))
                    using (var b = new SolidBrush(Color.FromArgb(a, Confetti[i % Confetti.Length]))) g.FillPath(b, path);
                }
            }

            // mascot
            if (peekP > 0.01)
            {
                var st = g.Save();
                g.TranslateTransform(836 + 75, 505 + 69 + (float)(60 * (1 - peekP)));
                g.RotateTransform((float)(Math.Sin(now / 260) * 4 * peekP));
                Mochi(g, -75, -69, 150);
                var sg = Shape(say, 24);
                float pw = Width(sg) + 32;
                Pill(g, sg, 24, 75 - 20 - pw / 2, -69 - 40, 16, 4, PinkDeep, Color.White, Pink, 3, PinkSoft, 4);
                g.Restore(st);
            }

            long qn = L(s, "queue");
            string hint = S(s, "hint");
            bool showHint = !active && idle && hint.Length > 0;
            bool showQueue = active && qn > 0 && t > 3600 && t < D - 900;
            hintAlpha += ((showHint ? 1f : 0f) - hintAlpha) * .18f;
            queueAlpha += ((showQueue ? 1f : 0f) - queueAlpha) * .18f;
            if (hintAlpha > .02) PillAlpha(g, Shape(hint, 27), 27, 622, 26, 8, hintAlpha, Plum);
            if (queueAlpha > .02) PillAlpha(g, Shape("后面还有 " + qn + " 位小可爱在排队", 23), 23, 622, 20, 5, queueAlpha, Plum);
        }

        void PillAlpha(Graphics g, List<Glyph> gl, float px, float top, float padX, float padY, float alpha, Color text)
        {
            int a = (int)(255 * Clamp(alpha, 0, 1));
            Pill(g, gl, px, W / 2f, top, padX, padY, Color.FromArgb(a, text), Color.FromArgb(a, 255, 255, 255), Color.FromArgb(a, Pink), 3, Color.FromArgb(a, PinkSoft), 5);
        }

        void DrawQuestion(Graphics g, double charT)
        {
            int n = q.Count;
            double step = n > 16 ? 45 : n > 8 ? 70 : 95;
            float lh = qPx * 1.45f;
            for (int i = 0; i < n; i++)
            {
                double p = charT < 0 ? 0 : Seg(charT - i * step, 0, 380);
                if (p <= 0) continue;
                double b = BackOut(p), op = Smooth(p * 1.6);
                var c = q[i];
                var st = g.Save();
                g.TranslateTransform(c.X + c.W / 2, c.Y + lh / 2 + (float)(14 * (1 - b)));
                g.ScaleTransform((float)(.4 + .6 * b), (float)(.4 + .6 * b));
                g.RotateTransform((float)((1 - b) * (i % 2 == 1 ? -12 : 12)));
                using (var hb = new SolidBrush(Color.FromArgb((int)(217 * op), 255, 224, 102)))
                    g.FillRectangle(hb, -c.W / 2 - .5f, -lh / 2 + lh * .58f, c.W + 1, lh * .34f);
                using (var tb = new SolidBrush(Color.FromArgb((int)(255 * op), Ink)))
                    g.DrawString(c.S, c.F, tb, -c.W / 2, -lh / 2 + (lh - qPx) / 2 + qPx * .05f, Typo);
                g.Restore(st);
            }
        }
    }

    /// <summary>像鸭鸭「透明水层」一样的桌面透明窗口：逐像素透明、置顶、可拖动缩放、锁定后鼠标穿透。</summary>
    public class DesktopOverlay : Form
    {
        readonly DiceEngine engine;
        readonly Settings settings;
        readonly DiceRenderer renderer = new DiceRenderer();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly System.Windows.Forms.Timer timer;
        Bitmap buffer;
        bool locked;
        public event Action Changed;

        const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
        const int GWL_EXSTYLE = -20, WM_NCHITTEST = 0x84, HTCAPTION = 2, WM_MOUSEWHEEL = 0x20A, WM_EXITSIZEMOVE = 0x232;

        public DesktopOverlay(DiceEngine e, Settings s)
        {
            engine = e; settings = s; locked = s.OverlayLocked;
            Text = "摇骰子大冒险 · 桌面透明骰子";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            ApplyScale(s.OverlayScale, false);
            PlaceInitially();
            timer = new System.Windows.Forms.Timer { Interval = 33 };
            timer.Tick += (o, ev) => Frame();
            Shown += (o, ev) => { timer.Start(); Frame(); };
            FormClosed += (o, ev) => timer.Stop();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE;
                if (locked) cp.ExStyle |= WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        void PlaceInitially()
        {
            var size = Size;
            var p = new Point(settings.OverlayX, settings.OverlayY);
            bool onScreen = false;
            foreach (var sc in Screen.AllScreens)
                if (sc.WorkingArea.IntersectsWith(new Rectangle(p.X + 40, p.Y + 40, Math.Max(1, size.Width - 80), Math.Max(1, size.Height - 80)))) onScreen = true;
            if (settings.OverlayX == -1 && settings.OverlayY == -1 || !onScreen)
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                p = new Point(wa.Left + (wa.Width - size.Width) / 2, wa.Top + (wa.Height - size.Height) / 2);
            }
            Location = p;
        }

        public void Recenter()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
            Save();
        }

        public void ApplyScale(double sc, bool keepCenter)
        {
            sc = Math.Max(.3, Math.Min(2.0, sc));
            var c = new Point(Left + Width / 2, Top + Height / 2);
            settings.OverlayScale = sc;
            Size = new Size((int)Math.Round(DiceRenderer.W * sc), (int)Math.Round(DiceRenderer.H * sc));
            if (keepCenter) Location = new Point(c.X - Width / 2, c.Y - Height / 2);
            if (buffer != null) { buffer.Dispose(); buffer = null; }
        }

        public void SetLocked(bool v)
        {
            locked = v;
            settings.OverlayLocked = v;
            if (IsHandleCreated)
            {
                int ex = GetWindowLong(Handle, GWL_EXSTYLE);
                ex = v ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
                SetWindowLong(Handle, GWL_EXSTYLE, ex);
            }
            Frame();
        }

        void Save()
        {
            settings.OverlayX = Left; settings.OverlayY = Top;
            var h = Changed; if (h != null) h();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && !locked) { m.Result = (IntPtr)HTCAPTION; return; }
            if (m.Msg == WM_MOUSEWHEEL && !locked)
            {
                int delta = (short)((long)m.WParam >> 16);
                ApplyScale(settings.OverlayScale * (delta > 0 ? 1.06 : 1 / 1.06), true);
                Frame();
                Save();
                return;
            }
            if (m.Msg == WM_EXITSIZEMOVE) Save();
            base.WndProc(ref m);
        }

        void Frame()
        {
            if (!IsHandleCreated || !Visible) return;
            try
            {
                var st = engine.State(DateTime.UtcNow);
                int w = Width, h = Height;
                if (buffer == null || buffer.Width != w || buffer.Height != h)
                {
                    if (buffer != null) buffer.Dispose();
                    buffer = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                }
                using (var g = Graphics.FromImage(buffer))
                {
                    g.Clear(Color.Transparent);
                    g.ScaleTransform(w / (float)DiceRenderer.W, h / (float)DiceRenderer.H);
                    renderer.Render(g, st, clock.Elapsed.TotalMilliseconds, !locked);
                }
                Push(buffer);
            }
            catch (Exception ex)
            {
                timer.Stop();
                CrashLog.Write("桌面透明书", ex);
            }
        }

        // ---- Win32 per-pixel alpha ----
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; public POINT(int x, int y) { this.x = x; this.y = y; } }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        void Push(Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hBmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = SelectObject(mem, hBmp);
                var size = new SIZE(bmp.Width, bmp.Height);
                var src = new POINT(0, 0);
                var top = new POINT(Left, Top);
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, screen, ref top, ref size, mem, ref src, 0, ref blend, 2);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
                if (hBmp != IntPtr.Zero) { SelectObject(mem, old); DeleteObject(hBmp); }
                DeleteDC(mem);
            }
        }
    }
}
