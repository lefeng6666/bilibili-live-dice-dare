using System;
using System.Collections.Generic;
using System.Text;

namespace DiceDare
{
    /// <summary>Minimal QR Code generator (byte mode), after Project Nayuki's reference algorithm (MIT).</summary>
    public sealed class QrCode
    {
        public readonly int Size;
        readonly bool[,] mods;
        readonly bool[,] fn;
        readonly int version;
        readonly int ecl; // 0 = L, 1 = M

        static readonly int[,] EccPerBlock = {
            { -1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 } };
        static readonly int[,] NumBlocks = {
            { -1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
            { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 } };

        public bool Get(int x, int y) { return x >= 0 && y >= 0 && x < Size && y < Size && mods[y, x]; }

        public static QrCode Encode(string text, int eccLevel = 1)
        {
            var data = Encoding.UTF8.GetBytes(text);
            int ver = 1;
            for (; ; ver++)
            {
                if (ver > 40) throw new ArgumentException("内容过长，无法生成二维码");
                int cap = DataCodewords(ver, eccLevel) * 8;
                int used = 4 + (ver < 10 ? 8 : 16) + data.Length * 8;
                if (used <= cap) break;
            }
            var bits = new List<bool>();
            Append(bits, 4, 4);
            Append(bits, data.Length, ver < 10 ? 8 : 16);
            foreach (var b in data) Append(bits, b, 8);
            int capBits = DataCodewords(ver, eccLevel) * 8;
            Append(bits, 0, Math.Min(4, capBits - bits.Count));
            Append(bits, 0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capBits; pad ^= 0xEC ^ 0x11) Append(bits, pad, 8);
            var cw = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) cw[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            return new QrCode(ver, eccLevel, cw);
        }

        static void Append(List<bool> bb, int val, int len)
        {
            for (int i = len - 1; i >= 0; i--) bb.Add(((val >> i) & 1) != 0);
        }

        QrCode(int ver, int eccLevel, byte[] dataCodewords)
        {
            version = ver; ecl = eccLevel; Size = ver * 4 + 17;
            mods = new bool[Size, Size]; fn = new bool[Size, Size];
            DrawFunctionPatterns();
            DrawCodewords(AddEccAndInterleave(dataCodewords));
            int best = 0; long minPen = long.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m); DrawFormatBits(m);
                long p = Penalty();
                if (p < minPen) { minPen = p; best = m; }
                ApplyMask(m);
            }
            ApplyMask(best); DrawFormatBits(best);
        }

        void SetFn(int x, int y, bool dark) { mods[y, x] = dark; fn[y, x] = true; }
        static bool Bit(int v, int i) { return ((v >> i) & 1) != 0; }

        void DrawFunctionPatterns()
        {
            for (int i = 0; i < Size; i++) { SetFn(6, i, i % 2 == 0); SetFn(i, 6, i % 2 == 0); }
            DrawFinder(3, 3); DrawFinder(Size - 4, 3); DrawFinder(3, Size - 4);
            var ap = AlignPositions();
            int n = ap.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    if (!(i == 0 && j == 0 || i == 0 && j == n - 1 || i == n - 1 && j == 0)) DrawAlign(ap[i], ap[j]);
            DrawFormatBits(0);
            DrawVersion();
        }

        void DrawFormatBits(int mask)
        {
            int data = ((ecl == 0 ? 1 : 0) << 3) | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            for (int i = 0; i <= 5; i++) SetFn(8, i, Bit(bits, i));
            SetFn(8, 7, Bit(bits, 6)); SetFn(8, 8, Bit(bits, 7)); SetFn(7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) SetFn(14 - i, 8, Bit(bits, i));
            for (int i = 0; i < 8; i++) SetFn(Size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) SetFn(8, Size - 15 + i, Bit(bits, i));
            SetFn(8, Size - 8, true);
        }

        void DrawVersion()
        {
            if (version < 7) return;
            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (version << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                bool b = Bit(bits, i);
                int a = Size - 11 + i % 3, c = i / 3;
                SetFn(a, c, b); SetFn(c, a, b);
            }
        }

        void DrawFinder(int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < Size && yy >= 0 && yy < Size) SetFn(xx, yy, d != 2 && d != 4);
                }
        }

        void DrawAlign(int x, int y)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    SetFn(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        int[] AlignPositions()
        {
            if (version == 1) return new int[0];
            int num = version / 7 + 2;
            int step = (version * 8 + num * 3 + 5) / (num * 4 - 4) * 2;
            var r = new int[num];
            r[0] = 6;
            for (int i = num - 1, pos = Size - 7; i >= 1; i--, pos -= step) r[i] = pos;
            return r;
        }

        static int RawModules(int ver)
        {
            int r = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int num = ver / 7 + 2;
                r -= (25 * num - 10) * num - 55;
                if (ver >= 7) r -= 36;
            }
            return r;
        }

        static int DataCodewords(int ver, int e) { return RawModules(ver) / 8 - EccPerBlock[e, ver] * NumBlocks[e, ver]; }

        byte[] AddEccAndInterleave(byte[] data)
        {
            int numBlocks = NumBlocks[ecl, version], eccLen = EccPerBlock[ecl, version];
            int raw = RawModules(version) / 8;
            int numShort = numBlocks - raw % numBlocks, shortLen = raw / numBlocks;
            var div = RsDivisor(eccLen);
            var blocks = new byte[numBlocks][];
            for (int i = 0, k = 0; i < numBlocks; i++)
            {
                int len = shortLen - eccLen + (i < numShort ? 0 : 1);
                var dat = new byte[len];
                Array.Copy(data, k, dat, 0, len); k += len;
                var ecc = RsRemainder(dat, div);
                var block = new byte[shortLen + 1];
                Array.Copy(dat, block, len);
                Array.Copy(ecc, 0, block, block.Length - eccLen, eccLen);
                blocks[i] = block;
            }
            var result = new List<byte>(raw);
            for (int i = 0; i < blocks[0].Length; i++)
                for (int j = 0; j < blocks.Length; j++)
                    if (i != shortLen - eccLen || j >= numShort) result.Add(blocks[j][i]);
            return result.ToArray();
        }

        static byte[] RsDivisor(int degree)
        {
            var r = new byte[degree];
            r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    r[j] = Mul(r[j], root);
                    if (j + 1 < degree) r[j] ^= r[j + 1];
                }
                root = Mul(root, 2);
            }
            return r;
        }

        static byte[] RsRemainder(byte[] data, byte[] div)
        {
            var r = new byte[div.Length];
            foreach (var b in data)
            {
                int factor = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= Mul(div[i], factor);
            }
            return r;
        }

        static byte Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        void DrawCodewords(byte[] data)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < Size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? Size - 1 - vert : vert;
                        if (!fn[y, x] && i < data.Length * 8)
                        {
                            mods[y, x] = Bit(data[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
            }
        }

        void ApplyMask(int m)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    bool inv;
                    switch (m)
                    {
                        case 0: inv = (x + y) % 2 == 0; break;
                        case 1: inv = y % 2 == 0; break;
                        case 2: inv = x % 3 == 0; break;
                        case 3: inv = (x + y) % 3 == 0; break;
                        case 4: inv = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: inv = x * y % 2 + x * y % 3 == 0; break;
                        case 6: inv = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: inv = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (inv && !fn[y, x]) mods[y, x] = !mods[y, x];
                }
        }

        long Penalty()
        {
            long p = 0;
            for (int y = 0; y < Size; y++)
            {
                int run = 1;
                for (int x = 1; x < Size; x++)
                {
                    if (mods[y, x] == mods[y, x - 1]) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                    else run = 1;
                }
            }
            for (int x = 0; x < Size; x++)
            {
                int run = 1;
                for (int y = 1; y < Size; y++)
                {
                    if (mods[y, x] == mods[y - 1, x]) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                    else run = 1;
                }
            }
            for (int y = 0; y < Size - 1; y++)
                for (int x = 0; x < Size - 1; x++)
                {
                    bool c = mods[y, x];
                    if (c == mods[y, x + 1] && c == mods[y + 1, x] && c == mods[y + 1, x + 1]) p += 3;
                }
            int dark = 0;
            foreach (var b in mods) if (b) dark++;
            int total = Size * Size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            p += Math.Max(0, k) * 10;
            return p;
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++) sb.Append(mods[y, x] ? '1' : '0');
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
