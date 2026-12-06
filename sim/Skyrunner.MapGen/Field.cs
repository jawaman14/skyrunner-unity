using System;

namespace Skyrunner.MapGen
{
    /// <summary>
    /// A square grid of values over the map, in world metres: x east, y north, both from -Size/2 to +Size/2. Node (i, j)
    /// is column i (west to east) and row j (north to south), so row 0 is the north edge, as an image is drawn.
    /// </summary>
    public sealed class Field
    {
        public readonly int N;
        public readonly double Size;
        public readonly double[] V;

        public Field(int n, double size)
        {
            N = n;
            Size = size;
            V = new double[n * n];
        }

        public double Cell => Size / (N - 1);
        public double this[int i, int j]
        {
            get => V[j * N + i];
            set => V[j * N + i] = value;
        }

        public double X(int i) => -Size / 2 + i * Cell;
        public double Y(int j) => Size / 2 - j * Cell;
        public double Fi(double x) => (x + Size / 2) / Cell;
        public double Fj(double y) => (Size / 2 - y) / Cell;
        public bool In(int i, int j) => i >= 0 && j >= 0 && i < N && j < N;

        /// <summary>The nearest node to a point, clamped to the grid.</summary>
        public (int i, int j) Node(double x, double y) =>
            (Math.Clamp((int)Math.Floor(Fi(x) + 0.5), 0, N - 1), Math.Clamp((int)Math.Floor(Fj(y) + 0.5), 0, N - 1));

        /// <summary>Bilinear sample at a world point (clamped at the edges).</summary>
        public double At(double x, double y)
        {
            double fi = Math.Clamp(Fi(x), 0, N - 1.000001), fj = Math.Clamp(Fj(y), 0, N - 1.000001);
            int i = (int)fi, j = (int)fj;
            double u = fi - i, v = fj - j;
            return this[i, j] * (1 - u) * (1 - v) + this[i + 1, j] * u * (1 - v) + this[i, j + 1] * (1 - u) * v + this[i + 1, j + 1] * u * v;
        }

        /// <summary>The field resampled onto an n by n grid over the same square.</summary>
        public Field Resample(int n)
        {
            var f = new Field(n, Size);
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    f[i, j] = At(f.X(i), f.Y(j));
            return f;
        }

        public Field Copy()
        {
            var f = new Field(N, Size);
            Array.Copy(V, f.V, V.Length);
            return f;
        }

        /// <summary>Distance in metres from every node to the nearest node where <paramref name="source"/> holds (two chamfer passes).</summary>
        public static double[] Chamfer(Field f, Func<int, bool> source)
        {
            int n = f.N;
            var d = new double[n * n];
            for (int k = 0; k < d.Length; k++)
                d[k] = source(k) ? 0 : double.PositiveInfinity;
            double c1 = f.Cell, c2 = f.Cell * Math.Sqrt(2);
            for (int pass = 0; pass < 2; pass++)
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int ii = pass == 0 ? i : n - 1 - i, jj = pass == 0 ? j : n - 1 - j, sg = pass == 0 ? -1 : 1;
                        int k = jj * n + ii;
                        double v = d[k];
                        if (ii + sg >= 0 && ii + sg < n) v = Math.Min(v, d[k + sg] + c1);
                        if (jj + sg >= 0 && jj + sg < n)
                        {
                            v = Math.Min(v, d[k + sg * n] + c1);
                            if (ii + sg >= 0 && ii + sg < n) v = Math.Min(v, d[k + sg * n + sg] + c2);
                            if (ii - sg >= 0 && ii - sg < n) v = Math.Min(v, d[k + sg * n - sg] + c2);
                        }
                        d[k] = v;
                    }
            return d;
        }

        public static readonly (int di, int dj)[] Eight =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
        };

        /// <summary>The steepest slope at a node (rise over run, against its eight neighbours).</summary>
        public double Slope(int i, int j)
        {
            double h = this[i, j], s = 0;
            foreach (var (di, dj) in Eight)
            {
                int a = i + di, b = j + dj;
                if (!In(a, b))
                    continue;
                double run = Cell * (di != 0 && dj != 0 ? Math.Sqrt(2) : 1);
                s = Math.Max(s, Math.Abs(this[a, b] - h) / run);
            }
            return s;
        }
    }
}
