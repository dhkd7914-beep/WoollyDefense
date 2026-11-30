using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Offline asset packing only. The Unity loader owns cell sizes, pivots and timing.
class WoollySpriteBake
{
    static string root, output, templateKey;
    static string FileAt(string dir, string sub, string key)
    {
        return Path.Combine(dir, sub, key + ".png");
    }

    static int Clamp(int x, int min, int max)
    {
        return Math.Max(min, Math.Min(max, x));
    }

    static int Round(double v)
    {
        return (int)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    static int R(int c)
    {
        return (c >> 16) & 255;
    }

    static int G(int c)
    {
        return (c >> 8) & 255;
    }

    static int B(int c)
    {
        return c & 255;
    }

    static int Rgb(int r, int g, int b)
    {
        return unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
    }

    static int Dist(int a, int b)
    {
        int r = R(a) - R(b), g = G(a) - G(b), bl = B(a) - B(b);
        return 2 * r * r + 3 * g * g + 2 * bl * bl;
    }

    class Raster
    {
        public int W, H;
        public int[] P;
        public Raster(int w, int h)
        {
            W = w;
            H = h;
            P = new int[w * h];
        }

        public Raster(string path)
        {
            using (var b = new Bitmap(path))
            {
                W = b.Width;
                H = b.Height;
                P = new int[W * H];
                var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(d.Scan0, P, 0, P.Length);
                b.UnlockBits(d);
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var b = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            {
                var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(P, 0, d.Scan0, P.Length);
                b.UnlockBits(d);
                b.Save(path, ImageFormat.Png);
            }
        }

        public Rectangle Bounds(int x, int y, int w, int h)
        {
            int l = w, t = h, r = -1, b = -1;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                    if ((uint)P[x + i + (y + j) * W] >> 24 > 64)
                    {
                        l = Math.Min(l, i);
                        t = Math.Min(t, j);
                        r = Math.Max(r, i);
                        b = Math.Max(b, j);
                    }

            if (r < 0)
                throw new Exception("Blank raster");
            return Rectangle.FromLTRB(l, t, r + 1, b + 1);
        }

        public Raster Cut(Rectangle rect)
        {
            var o = new Raster(rect.Width, rect.Height);
            for (int j = 0; j < o.H; j++)
                Array.Copy(P, (rect.Top + j) * W + rect.Left, o.P, j * o.W, o.W);
            return o;
        }

        public void Paste(Raster src, int x, int y)
        {
            for (int j = 0; j < src.H; j++)
                Array.Copy(src.P, j * src.W, P, (y + j) * W + x, src.W);
        }
    }

    class Palette
    {
        public int[] C;
        Dictionary<int, int> lookup = new Dictionary<int, int>();
        public Palette(Raster[] poses, int n)
        {
            var hist = new Dictionary<int, int>();
            foreach (var r in poses)
                for (int i = 0; i < r.P.Length; i += 3)
                {
                    int c = r.P[i];
                    if (c == 0)
                        continue;
                    c = Rgb(R(c) & 248, G(c) & 248, B(c) & 248);
                    int f;
                    hist.TryGetValue(c, out f);
                    hist[c] = f + 1;
                }

            var entries = hist.OrderByDescending(e => e.Value).ToArray();
            var chosen = new List<int>();
            chosen.Add(entries[0].Key);
            while (chosen.Count < n)
            {
                double best = 0;
                int pick = chosen[0];
                foreach (var e in entries)
                {
                    double score = Math.Pow(e.Value, 0.76) * chosen.Min(v => Dist(v, e.Key));
                    if (score > best)
                    {
                        best = score;
                        pick = e.Key;
                    }
                }

                if (best == 0)
                    break;
                chosen.Add(pick);
            }

            C = chosen.ToArray();
            for (int it = 0; it < 7; it++)
            {
                var sums = new long[C.Length, 4];
                foreach (var e in entries)
                {
                    int k = Closest(e.Key);
                    sums[k, 0] += (long)R(e.Key) * e.Value;
                    sums[k, 1] += (long)G(e.Key) * e.Value;
                    sums[k, 2] += (long)B(e.Key) * e.Value;
                    sums[k, 3] += e.Value;
                }

                for (int k = 0; k < C.Length; k++)
                {
                    long f = sums[k, 3];
                    if (f != 0)
                        C[k] = Rgb((int)(sums[k, 0] / f) + 3, (int)(sums[k, 1] / f) + 3, (int)(sums[k, 2] / f) + 3);
                }
            }
        }

        int Closest(int c)
        {
            int best = int.MaxValue, idx = 0;
            for (int k = 0; k < C.Length; k++)
            {
                int d = Dist(c, C[k]);
                if (d < best)
                {
                    best = d;
                    idx = k;
                }
            }

            return idx;
        }

        public int Map(int c)
        {
            int key = Rgb(R(c) & 252, G(c) & 252, B(c) & 252);
            int value;
            if (!lookup.TryGetValue(key, out value))
            {
                value = C[Closest(key)];
                lookup[key] = value;
            }

            return value;
        }
    }

    struct PoseMotion
    {
        public int p;
        public double lean, twist;
    }

    static PoseMotion Motion(int row, int f, int count, bool enemy)
    {
        double t = (double)f / (count - 1), loop = 2 * Math.PI * f / count;
        int p = 0;
        double lean = 0, twist = 0;
        if (row == 0)
        {
            lean = Math.Sin(loop) * .017;
            twist = Math.Sin(loop + .4) * .014;
        }
        else if (row == 1)
        {
            p = t >= .29 && t < .80 ? 1 : 0;
            lean = t < .29 ? .10 * Math.Sin(t / .29 * Math.PI / 2) : t < .80 ? -.10 * Math.Sin((t - .29) / .51 * Math.PI) : .045 * Math.Sin((t - .8) / .2 * Math.PI);
            twist = -lean * .30;
        }
        else if (enemy || row == 5)
        {
            p = t >= .36 ? (enemy ? 2 : 4) : 0;
            lean = t < .36 ? .09 * Math.Sin(t / .36 * Math.PI / 2) : .065 * Math.Exp(-6 * (t - .36));
        }
        else if (row == 2)
        {
            p = t > .20 && t < .90 ? 2 : 0;
            lean = .07 * Math.Sin(t * 2 * Math.PI);
            twist = -.025 * Math.Sin(t * Math.PI);
        }
        else if (row == 3)
        {
            p = t > .20 && t < .70 ? 2 : 0;
            lean = .035 * Math.Sin(t * 2 * Math.PI);
        }
        else if (row == 4)
        {
            p = t >= .25 ? 3 : 0;
            lean = .04 * Math.Sin(t * 2 * Math.PI);
            twist = .03 * Math.Sin(t * 2 * Math.PI);
        }

        return new PoseMotion
        {
            p = p,
            lean = lean,
            twist = twist
        };
    }

    // Resample on the native pixel grid using opacity coverage and a common palette for all poses.
    static int Sample(Raster src, double sx, double sy, double scalex, double scaley, Palette pal)
    {
        double dx = .42 / scalex, dy = .42 / scaley;
        int sumR = 0, sumG = 0, sumB = 0, n = 0;
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
            {
                int x = (int)Math.Floor(sx + (i - 1.5) * dx / 1.5), y = (int)Math.Floor(sy + (j - 1.5) * dy / 1.5);
                if (x < 0 || y < 0 || x >= src.W || y >= src.H)
                    continue;
                int c = src.P[y * src.W + x];
                if (c == 0)
                    continue;
                sumR += R(c);
                sumG += G(c);
                sumB += B(c);
                n++;
            }

        if (n < 8)
            return 0;
        return pal.Map(Rgb(sumR / n, sumG / n, sumB / n));
    }

    static Raster Render(Raster src, Palette pal, int cell, double cx, double ground, double width, double height, PoseMotion motion, float[] flow)
    {
        int pad = 12;
        var overscan = new Raster(cell + 2 * pad, cell + 2 * pad);
        double sx = width / src.W, sy = height / src.H;
        double top = ground - height;
        double left = Math.Max(1.5, Math.Min(cell - 1.5 - width, cx - width * .5));
        for (int y = -pad; y < cell + pad; y++)
            for (int x = -pad; x < cell + pad; x++)
            {
                double v = (y + .5 - top) / height, u = (x + .5 - left) / width;
                if (u < -.20 || u > 1.20 || v < -.18 || v > 1.18)
                    continue;
                double nearTop = 1 - Math.Max(0, Math.Min(1, v));
                u -= motion.lean * nearTop;
                v -= motion.twist * (u - .5);
                if (flow != null)
                {
                    double a = Math.Max(0, Math.Min(8, u * 8)), b = Math.Max(0, Math.Min(8, v * 8));
                    int ix = Math.Min(7, (int)a), iy = Math.Min(7, (int)b);
                    double fx = a - ix, fy = b - iy, dx = 0, dy = 0;
                    for (int j = 0; j < 2; j++)
                        for (int i = 0; i < 2; i++)
                        {
                            double w = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy);
                            int k = ((iy + j) * 9 + ix + i) * 2;
                            dx += w * flow[k];
                            dy += w * flow[k + 1];
                        }

                    u += dx;
                    v += dy;
                }

                overscan.P[(y + pad) * overscan.W + x + pad] = Sample(src, u * src.W, v * src.H, sx, sy, pal);
            }

        var ink = overscan.Bounds(0, 0, overscan.W, overscan.H);
        if (ink.Width > cell - 2 || ink.Height > cell - 2)
        {
            double shrink = Math.Min((cell - 3.0) / ink.Width, (cell - 3.0) / ink.Height);
            return Render(src, pal, cell, cx, ground, width * shrink, height * shrink, motion, flow);
        }

        int xoff = Clamp(pad, ink.Right - (cell - 1), ink.Left - 1), yoff = Clamp(pad, ink.Bottom - (cell - 1), ink.Top - 1);
        return overscan.Cut(new Rectangle(xoff, yoff, cell, cell));
    }

    static Raster Fit(Raster src, Palette pal, int cell, Rectangle basis)
    {
        double scale = Math.Min(basis.Width / (double)src.W, basis.Height / (double)src.H);
        return Render(src, pal, cell, cell * .5, basis.Bottom, scale * src.W, scale * src.H, new PoseMotion(), null);
    }

    static void Sheet(Raster[] keys, Palette pal, string unit, string sub, int nrows, bool enemy, bool hero)
    {
        var old = new FrameGeometry(sub, nrows);
        int s = old.H / nrows, n = old.W / s;
        var result = new Raster(old.W, old.H);
        var readFlow = Path.Combine(root, "Template", templateKey, sub + ".bin");
        float[] all = null;
        if (File.Exists(readFlow))
        {
            byte[] data = File.ReadAllBytes(readFlow);
            all = new float[data.Length / 4];
            Buffer.BlockCopy(data, 0, all, 0, data.Length);
            if (all.Length != n * nrows * 162)
                throw new Exception("Bad motion field " + unit);
        }

        Rectangle idle = old.Bounds(0, 0, s, s);
        double idleH = idle.Height * (enemy ? 1.02 : hero ? 1.15 : 1.09);
        double baseScale = Math.Min(idleH / keys[0].H, (s * (enemy ? .88 : hero ? .77 : .74)) / keys[0].W);
        for (int row = 0; row < nrows; row++)
            for (int f = 0; f < n; f++)
            {
                Rectangle bounds = old.Bounds(f * s, row * s, s, s);
                var movement = Motion(row, f, n, enemy);
                var key = keys[movement.p];
                // Different drawings have different page scales. Keep silhouette ratio and old body footprint.
                double hScale = bounds.Height / (double)idle.Height;
                double wScale = bounds.Width / (double)idle.Width;
                double targetH = idleH * hScale, targetW = baseScale * keys[0].W * wScale;
                double scale = movement.p == 0 ? baseScale * (.75 * hScale + .25 * wScale) : Math.Min(targetH / key.H, targetW / key.W * 1.32);
                if (movement.p != 0 && row != 3)
                    scale = Math.Max(scale, Math.Min(targetH / key.H * 1.07, s * .82 / key.W));
                double width = key.W * scale, height = key.H * scale;
                if (movement.p == 0)
                {
                    width *= Math.Min(1.09, Math.Max(.94, Math.Sqrt(wScale / Math.Max(.4, hScale))));
                    height = Math.Min(height, targetH * 1.05);
                }

                double ground = Math.Min(s - 1.6, bounds.Bottom);
                double fit = Math.Min(1, Math.Min((s - 5) / width, (ground - 2) / height));
                width *= fit;
                height *= fit;
                double cx = s * .5 + (bounds.Left + bounds.Width * .5 - idle.Left - idle.Width * .5) * .72;
                float[] field = null;
                if (all != null)
                {
                    field = new float[162];
                    Array.Copy(all, (row * n + f) * 162, field, 0, 162);
                }

                var frame = Render(key, pal, s, cx, ground, width, height, movement, field);
                result.Paste(frame, f * s, row * s);
            }

        result.Save(FileAt(output, sub, unit));
    }

    sealed class FrameGeometry
    {
        public readonly int W, H;
        readonly Rectangle[] frames;
        readonly int columns, size;
        public FrameGeometry(string kind, int rows)
        {
            string path = Path.Combine(root, "Template", templateKey, kind + ".txt");
            var lines = File.ReadAllLines(path).Select(line => line.Split(',').Select(int.Parse).ToArray()).ToArray();
            W = lines[0][0];
            H = lines[0][1];
            size = H / rows;
            columns = W / size;
            frames = lines.Skip(1).Select(r => new Rectangle(r[0], r[1], r[2], r[3])).ToArray();
            if (frames.Length != columns * rows)
                throw new InvalidDataException(path);
        }

        public Rectangle Bounds(int x, int y, int w, int h)
        {
            return frames[y / size * columns + x / size];
        }
    }

    static Raster[] LoadDrawings(string path, int count, bool frozen)
    {
        var master = new Raster(path);
        if (master.W % count != 0)
            throw new InvalidDataException("The master must contain equal-width pose cells.");
        int pitch = master.W / count;
        var poses = new Raster[count];
        var dims = File.ReadAllLines(Path.Combine(root, "Template", templateKey, "poses.txt"));
        for (int i = 0; i < count; i++)
        {
            Rectangle box;
            if (frozen)
            {
                var wh = dims[i].Split(',').Select(int.Parse).ToArray();
                box = new Rectangle(i * pitch + (pitch - wh[0]) / 2, master.H - 8 - wh[1], wh[0], wh[1]);
            }
            else
            {
                box = master.Bounds(i * pitch, 0, pitch, master.H);
                box.X += i * pitch;
            }

            poses[i] = master.Cut(box);
        }

        return poses;
    }

    static void Main(string[] args)
    {
        root = args[0];
        output = args[1];
        templateKey = args[2];
        string unit = args[3];
        bool hero = args[4] == "Hero", enemy = args[4] == "Monster";
        var keys = LoadDrawings(args[5], enemy ? 3 : 5, args[6] == "frozen");
        var pal = new Palette(keys, enemy || hero ? 23 : 19);
        var old = new FrameGeometry("Units", 1);
        int factor = hero || enemy ? 4 : 5;
        int grid = old.W / factor;
        var bounds = old.Bounds(0, 0, old.W, old.H);
        int bottom = Clamp(Round((double)bounds.Bottom / factor), 2, grid - 1);
        int height = Clamp(Round(bounds.Height / (double)factor * (hero ? 1.07 : 1.04)), 1, bottom - 2);
        int width = Clamp(Round(Math.Max(bounds.Width * 1.2, bounds.Height * .74) / factor), 1, grid - 3);
        var glyph = Fit(keys[0], pal, grid, new Rectangle((grid - width) / 2, bottom - height, width, height));
        var portrait = new Raster(old.W, old.H);
        for (int y = 0; y < old.H; y++)
            for (int x = 0; x < old.W; x++)
                portrait.P[y * old.W + x] = glyph.P[(y / factor) * grid + x / factor];
        portrait.Save(FileAt(output, "Units", unit));
        Sheet(keys, pal, unit, "UnitMotion", enemy ? 3 : 6, enemy, hero);
        if (hero)
            Sheet(keys, pal, unit, "UnitMotion/Camp", 1, false, true);
    }
}
