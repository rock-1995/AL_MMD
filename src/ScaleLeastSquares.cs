using System;

namespace ALMMD;

// Small, double-precision least squares: Givens QR followed by a one-sided
// Jacobi SVD of R. No normal equations; rank-deficient nuisance coordinates
// are allowed. The requested linear functional is tested against the nullspace.
internal sealed class ScaleLeastSquares
{
    private readonly double[,] r;
    private readonly double[] z;
    private readonly int n;
    public ScaleLeastSquares(int columns) { n = columns; r = new double[n, n]; z = new double[n]; }

    public void Add(ReadOnlySpan<double> coefficients, double answer, double weight = 1)
    {
        if (!(weight > 0)) return;
        Span<double> row = stackalloc double[n];
        double root = Math.Sqrt(weight);
        for (int j = 0; j < n; j++) row[j] = coefficients[j] * root;
        answer *= root;
        for (int j = 0; j < n; j++)
        {
            double b = row[j];
            if (b == 0) continue;
            double a = r[j, j], length = Hypot(a, b), c = a / length, s = b / length;
            r[j, j] = length;
            for (int k = j + 1; k < n; k++)
            {
                double old = r[j, k];
                r[j, k] = c * old + s * row[k]; row[k] = -s * old + c * row[k];
            }
            double prev = z[j]; z[j] = c * prev + s * answer; answer = -s * prev + c * answer;
        }
    }

    public Solution Solve()
    {
        var a = (double[,])r.Clone(); var v = new double[n, n];
        for (int j = 0; j < n; j++) v[j, j] = 1;
        for (int sweep = 0; sweep < 100; sweep++)
        {
            bool changed = false;
            for (int p = 0; p < n; p++) for (int q = p + 1; q < n; q++)
            {
                double pp = 0, qq = 0, pq = 0;
                for (int i = 0; i < n; i++) { pp += a[i,p]*a[i,p]; qq += a[i,q]*a[i,q]; pq += a[i,p]*a[i,q]; }
                if (Math.Abs(pq) <= 1e-14 * Math.Sqrt(pp * qq)) continue;
                double tau = (qq - pp) / (2 * pq);
                double t = Math.CopySign(1, tau) / (Math.Abs(tau) + Hypot(1, tau));
                double c = 1 / Math.Sqrt(1 + t * t), s = c * t;
                for (int i = 0; i < n; i++)
                {
                    double ap = a[i,p], aq = a[i,q]; a[i,p] = c*ap-s*aq; a[i,q] = s*ap+c*aq;
                    double vp = v[i,p], vq = v[i,q]; v[i,p] = c*vp-s*vq; v[i,q] = s*vp+c*vq;
                }
                changed = true;
            }
            if (!changed) break;
        }
        var singular = new double[n]; double max = 0;
        for (int j = 0; j < n; j++)
        { for (int i = 0; i < n; i++) singular[j] += a[i,j]*a[i,j]; singular[j] = Math.Sqrt(singular[j]); max = Math.Max(max,singular[j]); }
        // Float32 VMD samples are the input. This matches the offline rank
        // convention while all accumulation and decomposition remain double.
        double cutoff = max * 1e-8;
        var x = new double[n]; int rank = 0;
        for (int j = 0; j < n; j++)
        {
            if (singular[j] <= cutoff) continue;
            rank++;
            double factor = 0;
            for (int i = 0; i < n; i++) factor += a[i,j] * z[i];
            factor /= singular[j] * singular[j];
            for (int i = 0; i < n; i++) x[i] += v[i,j] * factor;
        }
        return new Solution(x, rank, singular, v, cutoff);
    }

    private static double Hypot(double a, double b)
    { a = Math.Abs(a); b = Math.Abs(b); double m = Math.Max(a,b); return m == 0 ? 0 : m * Math.Sqrt((a/m)*(a/m)+(b/m)*(b/m)); }

    internal sealed class Solution
    {
        public readonly double[] X, Singular;
        public readonly int Rank;
        private readonly double[,] v;
        private readonly double cutoff;
        public Solution(double[] x, int rank, double[] singular, double[,] v, double cutoff)
        { X=x; Rank=rank; Singular=singular; this.v=v; this.cutoff=cutoff; }
        public (bool Identified, double Value, double Gain) Quantity(double[] functional)
        {
            double value=0, nullNorm=0, norm=0, gain=0;
            for(int i=0;i<X.Length;i++) { value+=functional[i]*X[i]; norm+=functional[i]*functional[i]; }
            for(int j=0;j<X.Length;j++)
            {
                double dot=0; for(int i=0;i<X.Length;i++) dot+=functional[i]*v[i,j];
                if(Singular[j]<=cutoff) nullNorm+=dot*dot; else gain+=dot*dot/(Singular[j]*Singular[j]);
            }
            return (nullNorm <= norm*1e-12, value, Math.Sqrt(gain));
        }
    }
}
