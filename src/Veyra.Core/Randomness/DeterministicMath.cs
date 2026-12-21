using System;

namespace Veyra.Core.Randomness;

/// <summary>
/// Pure IEEE 754 double-precision implementations of transcendental and special math functions.
/// </summary>
/// <remarks>
/// Uses only IEEE 754 basic arithmetic (<c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>), bit conversions,
/// <see cref="Math.Sqrt(double)"/>, <see cref="Math.Abs(double)"/>, and <see cref="Math.Floor(double)"/>
/// so results are bit-identical across Windows, Linux, macOS, x64, and arm64.
/// Accuracy target: within 2 ulp over the documented domain.
/// </remarks>
public static class DeterministicMath
{
    private const double Ln2Hi = 6.93147180369123816490e-01;  // 0x3FE62E42FEE00000
    private const double Ln2Lo = 1.90821492927058770002e-10;  // 0x3DEA39EF35793C76
    private const double InvLn2 = 1.44269504088896338700e+00; // 0x3FF71547652B82FE

    private const double Two54 = 1.80143985094819840000e+16;  // 2^54
    private const double Two53 = 9.00719925474099200000e+15;  // 2^53
    private const double Huge = 1.0e+300;
    private const double Tiny = 1.0e-300;

    private const double Pi = 3.14159265358979311600e+00;      // 0x400921FB54442D18
    private const double PiHi = 3.14159265358979311600e+00;    // 0x400921FB54442D18
    private const double PiLo = 1.22464679914735317723e-16;    // 0x3CA1A62633145C07
    private const double PiOver2 = 1.57079632679489655800e+00; // 0x3FF921FB54442D18
    private const double PiOver2Lo = 6.12323399573676603587e-17; // 0x3C91A62633145C07
    private const double PiOver4 = 7.85398163397448278999e-01; // 0x3FE921FB54442D18

    // fdlibm e_log.c coefficients
    private const double Lg1 = 6.666666666666735130e-01;
    private const double Lg2 = 3.999999999940941908e-01;
    private const double Lg3 = 2.857142874366239149e-01;
    private const double Lg4 = 2.222219843214978396e-01;
    private const double Lg5 = 1.818357216161805012e-01;
    private const double Lg6 = 1.531383769920937332e-01;
    private const double Lg7 = 1.479819860511658591e-01;

    // fdlibm s_log1p.c coefficients
    private const double Lp1 = 6.666666666666735130e-01;
    private const double Lp2 = 3.999999999940941908e-01;
    private const double Lp3 = 2.857142874366239149e-01;
    private const double Lp4 = 2.222219843214978396e-01;
    private const double Lp5 = 1.818357216161805012e-01;
    private const double Lp6 = 1.531383769920937332e-01;
    private const double Lp7 = 1.479819860511658591e-01;

    // Exact IEEE 754 bit-split constants (avoids decimal-to-double rounding drift).
    private static readonly double _log10_2Hi = BitConverter.Int64BitsToDouble(0x3FD34413509F6000L);
    private static readonly double _log10_2Lo = BitConverter.Int64BitsToDouble(0x3D59FEF311F12B36L);
    private static readonly double _ivln10Hi = BitConverter.Int64BitsToDouble(0x3FDBCB7B15200000L);
    private static readonly double _ivln10Lo = BitConverter.Int64BitsToDouble(0x3DBB9438CA9AADD5L);

    // fdlibm e_exp.c coefficients
    private const double ExpOverflowThreshold = 7.09782712893383973096e+02;  // 0x40862E42FEFA39EF
    private const double ExpUnderflowThreshold = -7.45133219101941108420e+02; // 0xC0874910D52D3051
    private const double ExpP1 = 1.66666666666666019037e-01;
    private const double ExpP2 = -2.77777777770155933842e-03;
    private const double ExpP3 = 6.61375632143793436117e-05;
    private const double ExpP4 = -1.65339022054652515390e-06;
    private const double ExpP5 = 4.13813679705723846039e-08;

    // fdlibm s_expm1.c coefficients
    private const double Expm1Q1 = -3.33333333333331316428e-02;
    private const double Expm1Q2 = 1.58730158725481460165e-03;
    private const double Expm1Q3 = -7.93650757867487942473e-05;
    private const double Expm1Q4 = 4.00821782732936239552e-06;
    private const double Expm1Q5 = -2.01099218183624371326e-07;

    // fdlibm e_pow.c coefficients
    private const double PowL1 = 5.99999999999994648725e-01;
    private const double PowL2 = 4.28571428578550184252e-01;
    private const double PowL3 = 3.33333329818377432918e-01;
    private const double PowL4 = 2.72728123808534006489e-01;
    private const double PowL5 = 2.30660745775561754067e-01;
    private const double PowL6 = 2.06975017800338417784e-01;
    private const double PowCp = 9.61796693925975554329e-01;
    private const double PowCpH = 9.61796700954437255859e-01;
    private const double PowCpL = -7.02846165095275826516e-09;
    private const double PowIvln2H = 1.44269502162933349609e+00; // 0x3FF7154760000000
    private const double PowIvln2L = 1.92596299112661746887e-08; // 0x3E54AE0BF85DDF44
    private const double PowLg2H = 6.93147182464599609375e-01;   // 0x3FE62E4300000000
    private const double PowLg2L = -1.90465429995776804525e-09;  // 0xBE205C610CA86C39
    private const double PowDpH1 = 5.84962487220764160156e-01;   // 0x3FE2B80340000000
    private const double PowDpL1 = 1.35003920212974897128e-08;   // 0x3E4CFDEB43CFD006
    private const double PowOvt = 8.0085662595372944372e-0017;

    // fdlibm k_sin.c coefficients
    private const double SinS1 = -1.66666666666666324348e-01;
    private const double SinS2 = 8.33333333332248946124e-03;
    private const double SinS3 = -1.98412698298579493134e-04;
    private const double SinS4 = 2.75573137070700676789e-06;
    private const double SinS5 = -2.50507602534068634195e-08;
    private const double SinS6 = 1.58969099521155010221e-10;

    // fdlibm k_cos.c coefficients
    private const double CosC1 = 4.16666666666666019037e-02;
    private const double CosC2 = -1.38888888888741095749e-03;
    private const double CosC3 = 2.48015872894767294178e-05;
    private const double CosC4 = -2.75573143513906633035e-07;
    private const double CosC5 = 2.08757232129817482790e-09;
    private const double CosC6 = -1.13596475577881948265e-11;

    // fdlibm k_tan.c coefficients
    private static readonly double[] _tanT =
    [
        3.33333333333334091986e-01,
        1.33333333333201242699e-01,
        5.39682539762260521377e-02,
        2.18694882948595424599e-02,
        8.86323982359930005737e-03,
        3.59207910759131235356e-03,
        1.45620945432529025516e-03,
        5.88041240820264096874e-04,
        2.46463134818469906812e-04,
        7.81794442939557092300e-05,
        7.14072491382608190305e-05,
        -1.85586374855275456654e-05,
        2.59073051863633712884e-05,
    ];

    // fdlibm e_rem_pio2.c constants
    private const double InvPiOver2 = 6.36619772367581382433e-01;
    private const double Pio2_1 = 1.57079632673412561417e+00;
    private const double Pio2_1t = 6.07710050650619224932e-11;
    private const double Pio2_2 = 6.07710050630396597660e-11;
    private const double Pio2_2t = 2.02226624879595063154e-21;
    private const double Pio2_3 = 2.02226624871116645580e-21;
    private const double Pio2_3t = 8.47842766036889956997e-32;

    // 2/pi in 24-bit integer chunks for Payne-Hanek range reduction (fdlibm e_rem_pio2.c)
    private static readonly int[] _twoOverPi =
    [
        0xA2F983, 0x6E4E44, 0x1529FC, 0x2757D1, 0xF534DD, 0xC0DB62,
        0x95993C, 0x439041, 0xFE5163, 0xABDEBB, 0xC561B7, 0x246E3A,
        0x424DD2, 0xE00649, 0x2EEA09, 0xD1921C, 0xFE1DEB, 0x1CB129,
        0xA73EE8, 0x8235F5, 0x2EBB44, 0x84E99C, 0x7026B4, 0x5F7E41,
        0x3991D6, 0x398353, 0x39F49C, 0x845F8B, 0xBDF928, 0x3B1FF8,
        0x97FFDE, 0x05980F, 0xEF2F11, 0x8B5A0A, 0x6D1F6D, 0x367ECF,
        0x27CB09, 0xB74F46, 0x3F669E, 0x5FEA2D, 0x7527BA, 0xC7EBE5,
        0xF17B3D, 0x0739F7, 0x8A5292, 0xEA6BFB, 0x5FB11F, 0x8D5D08,
        0x560330, 0x46FC7B, 0x6BABF0, 0xCFBC20, 0x9AF436, 0x1DA9E3,
        0x91615E, 0xE61B08, 0x659985, 0x5F14A0, 0x68408D, 0xFFD880,
        0x4D7327, 0x310606, 0x1556CA, 0x73A8C9, 0x60E27B, 0xC08C6B,
    ];

    private static readonly double[] _piOver2Table =
    [
        1.57079625129699707031e+00, // 0x3FF921FB40000000
        7.54978941586159635335e-08, // 0x3E74442D00000000
        5.39030252995776476554e-15, // 0x3CF8469880000000
        3.28200341580791294123e-22, // 0x3B78CC5160000000
        1.27065575308067607349e-29, // 0x39F01B8380000000
        1.22933308981111328932e-36, // 0x387A252040000000
        2.73370053816464559624e-44, // 0x36E3822280000000
        2.16741683877804819444e-51, // 0x3569F31D00000000
    ];

    // fdlibm s_atan.c tables
    private static readonly double[] _atanHi =
    [
        4.63647609000806093515e-01, // atan(0.5)hi
        7.85398163397448278999e-01, // atan(1.0)hi
        9.82793723247329054082e-01, // atan(1.5)hi
        1.57079632679489655800e+00, // atan(inf)hi
    ];

    private static readonly double[] _atanLo =
    [
        2.26987774529616870924e-17, // atan(0.5)lo
        3.06161699786838301793e-17, // atan(1.0)lo
        1.39033110312309984516e-17, // atan(1.5)lo
        6.12323399573676603587e-17, // atan(inf)lo
    ];

    private static readonly double[] _atanPoly =
    [
        3.33333333333329318027e-01,
        -1.99999999998764832476e-01,
        1.42857142725034663711e-01,
        -1.11111104054623557880e-01,
        9.09088713343650656196e-02,
        -7.69187620504482999495e-02,
        6.66107313738753120669e-02,
        -5.83357013379057348645e-02,
        4.97687799461593236017e-02,
        -3.65315727442169155270e-02,
        1.62858201153657823623e-02,
    ];

    // fdlibm s_cbrt.c constants
    private const uint CbrtB1 = 715094163u;
    private const uint CbrtB2 = 696219795u;
    private const double CbrtC = 5.42857142857142815906e-01;
    private const double CbrtD = -7.05306122448979611050e-01;
    private const double CbrtE = 1.41428571428571436819e+00;
    private const double CbrtF = 1.60714285714285720630e+00;
    private const double CbrtG = 3.57142857142857150787e-01;

    // LogGamma constants: half log(2*pi) and Stirling coefficients.
    private const double LogPi = 1.14472988584940017414e+00;

    /// <summary>Returns the natural (base <c>e</c>) logarithm of <paramref name="x"/>.</summary>
    public static double Log(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        ulong bits = ToBits(x);
        int hx = (int)(bits >> 32);
        uint lx = (uint)bits;

        int k = 0;
        if (hx < 0x00100000)
        {
            // x < 2^-1022
            if (((hx & 0x7FFFFFFF) | (int)lx) == 0)
            {
                return -Two54 / 0.0; // -Inf
            }

            if (hx < 0)
            {
                return double.NaN;
            }

            k -= 54;
            x *= Two54;
            hx = GetHighWord(x);
        }

        if (hx >= 0x7FF00000)
        {
            return x + x;
        }

        k += (hx >> 20) - 1023;
        hx &= 0x000FFFFF;
        int i = (hx + 0x95F64) & 0x100000;
        x = SetHighWord(x, hx | (i ^ 0x3FF00000));
        k += i >> 20;

        double f = x - 1.0;
        if ((0x000FFFFF & (2 + hx)) < 3)
        {
            if (f == 0.0)
            {
                if (k == 0)
                {
                    return 0.0;
                }

                double dkz = k;
                return (dkz * Ln2Hi) + (dkz * Ln2Lo);
            }

            double r = f * f * (0.5 - (0.33333333333333333 * f));
            if (k == 0)
            {
                return f - r;
            }

            double dk = k;
            return (dk * Ln2Hi) - ((r - (dk * Ln2Lo)) - f);
        }

        double s = f / (2.0 + f);
        double dks = k;
        double z = s * s;
        i = hx - 0x6147A;
        double w = z * z;
        int j = 0x6B851 - hx;
        double t1 = w * (Lg2 + (w * (Lg4 + (w * Lg6))));
        double t2 = z * (Lg1 + (w * (Lg3 + (w * (Lg5 + (w * Lg7))))));
        i |= j;
        double rr = t2 + t1;
        if (i > 0)
        {
            double hfsq = 0.5 * f * f;
            if (k == 0)
            {
                return f - (hfsq - (s * (hfsq + rr)));
            }

            return (dks * Ln2Hi) - ((hfsq - ((s * (hfsq + rr)) + (dks * Ln2Lo))) - f);
        }
        else
        {
            if (k == 0)
            {
                return f - (s * (f - rr));
            }

            return (dks * Ln2Hi) - (((s * (f - rr)) - (dks * Ln2Lo)) - f);
        }
    }

    /// <summary>Returns <c>ln(1 + x)</c> accurately even when <paramref name="x"/> is close to zero.</summary>
    public static double Log1p(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        int hx = GetHighWord(x);
        int ax = hx & 0x7FFFFFFF;
        int k = 1;
        double c = 0.0;
        double f = x;
        int hu = 0;

        if (hx < 0x3FDA827A)
        {
            // x < 0.41422
            if (ax >= 0x3FF00000)
            {
                // |x| >= 1.0
                if (x == -1.0)
                {
                    return -Two54 / 0.0;
                }

                return (x - x) / (x - x); // NaN
            }

            if (ax < 0x3E200000)
            {
                // |x| < 2^-29
                if (Two54 + x > 0.0 && ax < 0x3C900000)
                {
                    return x;
                }

                return x - (x * x * 0.5);
            }

            if (hx > 0 || ax <= 0x3FD2BEC3)
            {
                k = 0;
                f = x;
                hu = 1;
            }
        }

        if (hx >= 0x7FF00000)
        {
            return x + x;
        }

        if (k != 0)
        {
            double u;
            if (hx < 0x43400000)
            {
                u = 1.0 + x;
                hu = GetHighWord(u);
                k = (hu >> 20) - 1023;
                c = k > 0 ? 1.0 - (u - x) : x - (u - 1.0);
                c /= u;
            }
            else
            {
                u = x;
                hu = GetHighWord(u);
                k = (hu >> 20) - 1023;
                c = 0.0;
            }

            hu &= 0x000FFFFF;
            if (hu < 0x6A09E)
            {
                u = SetHighWord(u, hu | 0x3FF00000);
            }
            else
            {
                k++;
                u = SetHighWord(u, hu | 0x3FE00000);
                hu = (0x00100000 - hu) >> 2;
            }

            f = u - 1.0;
        }

        double hfsq = 0.5 * f * f;
        if (hu == 0)
        {
            if (f == 0.0)
            {
                if (k == 0)
                {
                    return 0.0;
                }

                c += k * Ln2Lo;
                return (k * Ln2Hi) + c;
            }

            double rSmall = hfsq * (1.0 - (0.66666666666666666 * f));
            if (k == 0)
            {
                return f - rSmall;
            }

            return (k * Ln2Hi) - ((rSmall - ((k * Ln2Lo) + c)) - f);
        }

        double s = f / (2.0 + f);
        double z = s * s;
        double rr = z * (Lp1 + (z * (Lp2 + (z * (Lp3 + (z * (Lp4 + (z * (Lp5 + (z * (Lp6 + (z * Lp7))))))))))));
        if (k == 0)
        {
            return f - (hfsq - (s * (hfsq + rr)));
        }

        return (k * Ln2Hi) - (((hfsq - ((s * (hfsq + rr)) + ((k * Ln2Lo) + c))) - f));
    }

    /// <summary>Returns the base-2 logarithm of <paramref name="x"/>.</summary>
    public static double Log2(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        ulong bits = ToBits(x);
        int hx = (int)(bits >> 32);
        uint lx = (uint)bits;

        int k = 0;
        if (hx < 0x00100000)
        {
            if (((hx & 0x7FFFFFFF) | (int)lx) == 0)
            {
                return -Two54 / 0.0;
            }

            if (hx < 0)
            {
                return double.NaN;
            }

            k -= 54;
            x *= Two54;
            hx = GetHighWord(x);
        }

        if (hx >= 0x7FF00000)
        {
            return x + x;
        }

        if (hx == 0x3FF00000 && lx == 0)
        {
            return 0.0;
        }

        k += (hx >> 20) - 1023;
        hx &= 0x000FFFFF;
        int i = (hx + 0x95F64) & 0x100000;
        x = SetHighWord(x, hx | (i ^ 0x3FF00000));
        k += i >> 20;

        double y = k;
        double f = x - 1.0;
        double hfsq = 0.5 * f * f;
        double s = f / (2.0 + f);
        double z = s * s;
        double w = z * z;
        double t1 = w * (Lg2 + (w * (Lg4 + (w * Lg6))));
        double t2 = z * (Lg1 + (w * (Lg3 + (w * (Lg5 + (w * Lg7))))));
        double rr = t2 + t1;

        // Compute log(1+f) = hi + lo using Dekker split of f.
        double hi = f - hfsq;
        hi = SetLowWord(hi, 0);
        double lo = (f - hi) - hfsq + (s * (hfsq + rr));

        double valHi = hi * PowIvln2H;
        double valLo = ((lo + hi) * PowIvln2L) + (lo * PowIvln2H);

        // Add integer exponent y with TwoSum to retain precision.
        double wsum = y + valHi;
        valLo += (y - wsum) + valHi;
        return wsum + valLo;
    }

    /// <summary>Returns the base-10 logarithm of <paramref name="x"/>.</summary>
    public static double Log10(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        ulong bits = ToBits(x);
        int hx = (int)(bits >> 32);
        uint lx = (uint)bits;

        int k = 0;
        if (hx < 0x00100000)
        {
            if (((hx & 0x7FFFFFFF) | (int)lx) == 0)
            {
                return -Two54 / 0.0;
            }

            if (hx < 0)
            {
                return double.NaN;
            }

            k -= 54;
            x *= Two54;
            hx = GetHighWord(x);
        }

        if (hx >= 0x7FF00000)
        {
            return x + x;
        }

        if (hx == 0x3FF00000 && lx == 0)
        {
            return 0.0;
        }

        k += (hx >> 20) - 1023;
        hx &= 0x000FFFFF;
        int i = (hx + 0x95F64) & 0x100000;
        x = SetHighWord(x, hx | (i ^ 0x3FF00000));
        k += i >> 20;

        double y = k;
        double f = x - 1.0;
        double hfsq = 0.5 * f * f;
        double s = f / (2.0 + f);
        double z = s * s;
        double w = z * z;
        double t1 = w * (Lg2 + (w * (Lg4 + (w * Lg6))));
        double t2 = z * (Lg1 + (w * (Lg3 + (w * (Lg5 + (w * Lg7))))));
        double rr = t2 + t1;

        double hi = f - hfsq;
        hi = SetLowWord(hi, 0);
        double lo = (f - hi) - hfsq + (s * (hfsq + rr));

        // log10(x) = (hi + lo) * (ivln10_hi + ivln10_lo) + y * (log10_2hi + log10_2lo)
        double valHi = hi * _ivln10Hi;
        double valLo = ((lo + hi) * _ivln10Lo) + (lo * _ivln10Hi);
        double y2 = y * _log10_2Hi;
        double y1 = y * _log10_2Lo;

        double wsum = y2 + valHi;
        double lsum = (y2 - wsum) + valHi + valLo + y1;
        return wsum + lsum;
    }

    /// <summary>Returns <c>e</c> raised to the power <paramref name="x"/>.</summary>
    public static double Exp(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        int hx = GetHighWord(x);
        int xsb = (hx >> 31) & 1;
        hx &= 0x7FFFFFFF;

        if (hx >= 0x40862E42)
        {
            if (hx >= 0x7FF00000)
            {
                return xsb == 0 ? x : 0.0;
            }

            if (x > ExpOverflowThreshold)
            {
                return Huge * Huge; // +Inf
            }

            if (x < ExpUnderflowThreshold)
            {
                return Tiny * Tiny; // +0.0
            }
        }

        double hi = 0.0;
        double lo = 0.0;
        int k = 0;

        if (hx > 0x3FD62E42)
        {
            // |x| > 0.5 ln(2)
            double half = xsb == 0 ? 0.5 : -0.5;
            if (hx < 0x3FF0A2B2)
            {
                // |x| < 1.5 ln(2)
                hi = x - (xsb == 0 ? Ln2Hi : -Ln2Hi);
                lo = xsb == 0 ? Ln2Lo : -Ln2Lo;
                k = 1 - xsb - xsb;
            }
            else
            {
                k = (int)((InvLn2 * x) + half);
                double t = k;
                hi = x - (t * Ln2Hi);
                lo = t * Ln2Lo;
            }

            x = hi - lo;
        }
        else if (hx < 0x3E300000)
        {
            // |x| < 2^-28
            return 1.0 + x;
        }

        double xx = x * x;
        double c = x - (xx * (ExpP1 + (xx * (ExpP2 + (xx * (ExpP3 + (xx * (ExpP4 + (xx * ExpP5)))))))));
        if (k == 0)
        {
            return 1.0 - (((x * c) / (c - 2.0)) - x);
        }

        double y = 1.0 - ((lo - ((x * c) / (2.0 - c))) - hi);
        if (k >= -1021)
        {
            return ScalePow2(y, k);
        }

        return ScalePow2(y, k + 1000) * ScalePow2(1.0, -1000);
    }

    /// <summary>Returns <c>e^x - 1</c> accurately even when <paramref name="x"/> is close to zero.</summary>
    public static double Expm1(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        int hx = GetHighWord(x);
        int xsb = hx & unchecked((int)0x80000000);
        hx &= 0x7FFFFFFF;

        if (hx >= 0x4043687A)
        {
            // |x| >= 38.8...
            if (hx >= 0x40862E42)
            {
                if (hx >= 0x7FF00000)
                {
                    return xsb != 0 ? -1.0 : x;
                }

                if (x > ExpOverflowThreshold)
                {
                    return Huge * Huge;
                }
            }

            if (xsb != 0)
            {
                return -1.0;
            }
        }

        double hi = 0.0;
        double lo = 0.0;
        int k = 0;

        if (hx > 0x3FD62E42)
        {
            if (hx < 0x3FF0A2B2)
            {
                if (xsb == 0)
                {
                    hi = x - Ln2Hi;
                    lo = Ln2Lo;
                    k = 1;
                }
                else
                {
                    hi = x + Ln2Hi;
                    lo = -Ln2Lo;
                    k = -1;
                }
            }
            else
            {
                k = (int)((InvLn2 * x) + (xsb == 0 ? 0.5 : -0.5));
                double t = k;
                hi = x - (t * Ln2Hi);
                lo = t * Ln2Lo;
            }

            x = hi - lo;
            double c = (hi - x) - lo;
            return Expm1Reduced(x, hi, lo, c, k);
        }

        if (hx < 0x3C900000)
        {
            // |x| < 2^-54
            return x;
        }

        return Expm1Reduced(x, x, 0.0, 0.0, 0);
    }

    private static double Expm1Reduced(double x, double hi, double lo, double c, int k)
    {
        double hfx = 0.5 * x;
        double hxs = x * hfx;
        double r1 = 1.0 + (hxs * (Expm1Q1 + (hxs * (Expm1Q2 + (hxs * (Expm1Q3 + (hxs * (Expm1Q4 + (hxs * Expm1Q5)))))))));
        double t = 3.0 - (r1 * hfx);
        double e = hxs * ((r1 - t) / (6.0 - (x * t)));

        if (k == 0)
        {
            return x - ((x * e) - hxs);
        }

        e = (x * (e - c)) - c;
        e -= hxs;
        if (k == -1)
        {
            return (0.5 * (x - e)) - 0.5;
        }

        if (k == 1)
        {
            if (x < -0.25)
            {
                return -2.0 * (e - (x + 0.5));
            }

            return 1.0 + (2.0 * (x - e));
        }

        if (k <= -2 || k > 56)
        {
            double y = 1.0 - (e - x);
            return ScalePow2(y, k) - 1.0;
        }

        if (k < 20)
        {
            double twomk = SetHighWord(0.0, 0x3FF00000 - (0x00200000 >> k));
            double y = (twomk - (e - x));
            return ScalePow2(y, k);
        }
        else
        {
            double twomk = SetHighWord(0.0, (0x3FF - k) << 20);
            double y = x - (e + twomk);
            y += 1.0;
            return ScalePow2(y, k);
        }
    }

    /// <summary>Returns <paramref name="x"/> raised to the power <paramref name="y"/>.</summary>
    public static double Pow(double x, double y)
    {
        ulong xBits = ToBits(x);
        ulong yBits = ToBits(y);
        int hx = (int)(xBits >> 32);
        uint lx = (uint)xBits;
        int hy = (int)(yBits >> 32);
        uint ly = (uint)yBits;
        int ix = hx & 0x7FFFFFFF;
        int iy = hy & 0x7FFFFFFF;

        // y == ±0 -> 1.0 (even if x is NaN, per IEEE 754-2008 / .NET Math.Pow)
        if ((iy | (int)ly) == 0)
        {
            return 1.0;
        }

        // x == +1.0 -> 1.0 (even if y is NaN, per IEEE 754-2008 / .NET Math.Pow)
        if (hx == 0x3FF00000 && lx == 0)
        {
            return 1.0;
        }

        // NaN propagation
        if (ix > 0x7FF00000 || (ix == 0x7FF00000 && lx != 0)
            || iy > 0x7FF00000 || (iy == 0x7FF00000 && ly != 0))
        {
            return x + y;
        }

        // Classify y as integer: 0 = not integer, 1 = odd integer, 2 = even integer
        int yIsInt = 0;
        if (hx < 0)
        {
            if (iy >= 0x43400000)
            {
                yIsInt = 2; // |y| >= 2^53 is always an even integer
            }
            else if (iy >= 0x3FF00000)
            {
                int k = (iy >> 20) - 0x3FF;
                if (k > 20)
                {
                    uint j = ly >> (52 - k);
                    if ((j << (52 - k)) == ly)
                    {
                        yIsInt = (int)(2 - (j & 1));
                    }
                }
                else if (ly == 0)
                {
                    int j = ix;
                    _ = j;
                    int m = iy >> (20 - k);
                    if ((m << (20 - k)) == iy)
                    {
                        yIsInt = 2 - (m & 1);
                    }
                }
            }
        }

        // Special values of y
        if (ly == 0)
        {
            if (iy == 0x7FF00000)
            {
                // y == ±Inf
                if (((ix - 0x3FF00000) | (int)lx) == 0)
                {
                    return 1.0; // (±1)^±Inf == 1.0 (matches .NET Math.Pow / IEEE 754)
                }

                if (ix >= 0x3FF00000)
                {
                    return hy >= 0 ? y : 0.0;
                }

                return hy < 0 ? -y : 0.0;
            }

            if (iy == 0x3FF00000)
            {
                return hy < 0 ? 1.0 / x : x;
            }

            if (hy == 0x40000000)
            {
                return x * x;
            }

            if (hy == 0x3FE00000 && hx >= 0)
            {
                return Math.Sqrt(x);
            }
        }

        double ax = Math.Abs(x);

        // Special values of x: ±0, ±Inf, -1, +1
        if (lx == 0)
        {
            if (ix == 0x7FF00000 || ix == 0 || ix == 0x3FF00000)
            {
                double z = ax;
                if (hy < 0)
                {
                    z = 1.0 / z;
                }

                if (hx < 0)
                {
                    if (((ix - 0x3FF00000) | yIsInt) == 0)
                    {
                        z = (z - z) / (z - z); // (-1)^non-int = NaN
                    }
                    else if (yIsInt == 1)
                    {
                        z = -z;
                    }
                }

                return z;
            }
        }

        double s = 1.0;
        if (hx < 0)
        {
            if (yIsInt == 0)
            {
                return (x - x) / (x - x); // NaN
            }

            if (yIsInt == 1)
            {
                s = -1.0;
            }
        }

        // Compute log2(ax) as double-double (t1 + t2) using fdlibm e_pow.c algorithm
        int n = 0;
        if (ix < 0x00100000)
        {
            // subnormal x
            ax *= Two53;
            n -= 53;
            ix = GetHighWord(ax);
        }

        n += (ix >> 20) - 0x3FF;
        int jx = ix & 0x000FFFFF;
        ix = jx | 0x3FF00000;
        int idx;
        if (jx <= 0x3988E)
        {
            idx = 0; // ax < sqrt(3/2)
        }
        else if (jx < 0xBB67A)
        {
            idx = 1; // ax < sqrt(3)
        }
        else
        {
            idx = 0;
            n++;
            ix -= 0x00100000;
        }

        ax = SetHighWord(ax, ix);
        double bp = idx == 0 ? 1.0 : 1.5;
        double dpH = idx == 0 ? 0.0 : PowDpH1;
        double dpL = idx == 0 ? 0.0 : PowDpL1;

        double u = ax - bp;
        double v = 1.0 / (ax + bp);
        double ss = u * v;
        double sH = ss;
        sH = SetLowWord(sH, 0);
        double tH = SetHighWord(0.0, ((ix >> 1) | 0x20000000) + 0x00080000 + (idx << 18));
        double tL = ax - (tH - bp);
        double sL = v * ((u - (sH * tH)) - (sH * tL));

        double s2 = ss * ss;
        double rr = s2 * s2 * (PowL1 + (s2 * (PowL2 + (s2 * (PowL3 + (s2 * (PowL4 + (s2 * (PowL5 + (s2 * PowL6))))))))));
        rr += sL * (sH + ss);
        double s2H = sH * sH;
        tH = 3.0 + s2H + rr;
        tH = SetLowWord(tH, 0);
        tL = rr - ((tH - 3.0) - s2H);

        double u2 = sH * tH;
        double v2 = (sL * tH) + (tL * ss);
        double pH = u2 + v2;
        pH = SetLowWord(pH, 0);
        double pL = v2 - (pH - u2);
        double zH = PowCpH * pH;
        double zL = (PowCpL * pH) + (pL * PowCp) + dpL;

        double t = n;
        double t1 = ((zH + zL) + dpH) + t;
        t1 = SetLowWord(t1, 0);
        double t2 = zL - (((t1 - t) - dpH) - zH);

        // Compute y * (t1 + t2) split into high/low
        double y1 = y;
        y1 = SetLowWord(y1, 0);
        double pyL = ((y - y1) * t1) + (y * t2);
        double pyH = y1 * t1;
        double zres = pyL + pyH;

        int jz = GetHighWord(zres);
        uint lz = GetLowWord(zres);

        // Overflow / underflow check
        if (jz >= 0x40900000)
        {
            if (((jz - 0x40900000) | (int)lz) != 0)
            {
                return s * Huge * Huge; // overflow
            }

            if (pyL + PowOvt > zres - pyH)
            {
                return s * Huge * Huge; // overflow
            }
        }
        else if ((jz & 0x7FFFFFFF) >= 0x4090CC00)
        {
            if (((jz - unchecked((int)0xC090CC00)) | (int)lz) != 0)
            {
                return s * Tiny * Tiny; // underflow
            }

            if (pyL <= zres - pyH)
            {
                return s * Tiny * Tiny; // underflow
            }
        }

        // Compute s * 2^(pyH + pyL)
        int i = jz & 0x7FFFFFFF;
        int k2 = (i >> 20) - 0x3FF;
        int n2 = 0;
        if (i > 0x3FE00000)
        {
            n2 = jz + (0x00100000 >> (k2 + 1));
            k2 = ((n2 & 0x7FFFFFFF) >> 20) - 0x3FF;
            double nt = SetHighWord(0.0, n2 & ~(0x000FFFFF >> k2));
            n2 = ((n2 & 0x000FFFFF) | 0x00100000) >> (20 - k2);
            if (jz < 0)
            {
                n2 = -n2;
            }

            pyH -= nt;
        }

        double tExp = pyL + pyH;
        tExp = SetLowWord(tExp, 0);
        double uExp = tExp * PowLg2H;
        double vExp = ((pyL - (tExp - pyH)) * (PowLg2H + PowLg2L)) + (tExp * PowLg2L);
        double zExp = uExp + vExp;
        double wExp = vExp - (zExp - uExp);
        double tExp2 = zExp * zExp;
        double tExp1 = zExp - (tExp2 * (ExpP1 + (tExp2 * (ExpP2 + (tExp2 * (ExpP3 + (tExp2 * (ExpP4 + (tExp2 * ExpP5)))))))));
        double rExp = ((zExp * tExp1) / (tExp1 - 2.0)) - (wExp + (zExp * wExp));
        double finalVal = 1.0 - (rExp - zExp);

        if (n2 >= -1021)
        {
            finalVal = ScalePow2(finalVal, n2);
        }
        else
        {
            finalVal = ScalePow2(finalVal, n2 + 1000) * ScalePow2(1.0, -1000);
        }

        return s * finalVal;
    }

    /// <summary>Returns the sine of the angle <paramref name="x"/> (in radians).</summary>
    public static double Sin(double x)
    {
        if (!double.IsFinite(x))
        {
            return double.NaN;
        }

        int ix = GetHighWord(x) & 0x7FFFFFFF;
        if (ix <= 0x3FE921FB)
        {
            // |x| <= pi/4
            return KernelSin(x, 0.0, false);
        }

        int n = RemPio2(x, out double y0, out double y1);
        return (n & 3) switch
        {
            0 => KernelSin(y0, y1, true),
            1 => KernelCos(y0, y1),
            2 => -KernelSin(y0, y1, true),
            _ => -KernelCos(y0, y1),
        };
    }

    /// <summary>Returns the cosine of the angle <paramref name="x"/> (in radians).</summary>
    public static double Cos(double x)
    {
        if (!double.IsFinite(x))
        {
            return double.NaN;
        }

        int ix = GetHighWord(x) & 0x7FFFFFFF;
        if (ix <= 0x3FE921FB)
        {
            return KernelCos(x, 0.0);
        }

        int n = RemPio2(x, out double y0, out double y1);
        return (n & 3) switch
        {
            0 => KernelCos(y0, y1),
            1 => -KernelSin(y0, y1, true),
            2 => -KernelCos(y0, y1),
            _ => KernelSin(y0, y1, true),
        };
    }

    /// <summary>Returns the tangent of the angle <paramref name="x"/> (in radians).</summary>
    public static double Tan(double x)
    {
        if (!double.IsFinite(x))
        {
            return double.NaN;
        }

        int ix = GetHighWord(x) & 0x7FFFFFFF;
        if (ix <= 0x3FE921FB)
        {
            return KernelTan(x, 0.0, 1);
        }

        int n = RemPio2(x, out double y0, out double y1);
        return KernelTan(y0, y1, 1 - ((n & 1) << 1));
    }

    /// <summary>Returns the principal arc tangent of <paramref name="x"/> (in radians, <c>[-pi/2, pi/2]</c>).</summary>
    public static double Atan(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        int hx = GetHighWord(x);
        int ix = hx & 0x7FFFFFFF;
        int id;

        if (ix >= 0x44100000)
        {
            // |x| >= 2^66
            if (ix > 0x7FF00000 || (ix == 0x7FF00000 && GetLowWord(x) != 0))
            {
                return x + x;
            }

            return hx > 0 ? _atanHi[3] + _atanLo[3] : -_atanHi[3] - _atanLo[3];
        }

        if (ix < 0x3FDC0000)
        {
            // |x| < 0.4375
            if (ix < 0x3E200000)
            {
                // |x| < 2^-29
                return x;
            }

            id = -1;
        }
        else
        {
            x = Math.Abs(x);
            if (ix < 0x3FF30000)
            {
                // |x| < 1.1875
                if (ix < 0x3FE60000)
                {
                    // 7/16 <= |x| < 11/16
                    id = 0;
                    x = ((2.0 * x) - 1.0) / (2.0 + x);
                }
                else
                {
                    // 11/16 <= |x| < 19/16
                    id = 1;
                    x = (x - 1.0) / (x + 1.0);
                }
            }
            else if (ix < 0x40038000)
            {
                // 19/16 <= |x| < 39/16
                id = 2;
                x = (x - 1.5) / (1.0 + (1.5 * x));
            }
            else
            {
                id = 3;
                x = -1.0 / x;
            }
        }

        double z = x * x;
        double w = z * z;
        double s1 = z * (_atanPoly[0] + (w * (_atanPoly[2] + (w * (_atanPoly[4] + (w * (_atanPoly[6] + (w * (_atanPoly[8] + (w * _atanPoly[10]))))))))));
        double s2 = w * (_atanPoly[1] + (w * (_atanPoly[3] + (w * (_atanPoly[5] + (w * (_atanPoly[7] + (w * _atanPoly[9]))))))));

        if (id < 0)
        {
            return x - (x * (s1 + s2));
        }

        double result = _atanHi[id] - (((x * (s1 + s2)) - _atanLo[id]) - x);
        return hx < 0 ? -result : result;
    }

    /// <summary>Returns the angle in radians whose tangent is <c>y / x</c>, in <c>[-pi, pi]</c>.</summary>
    public static double Atan2(double y, double x)
    {
        if (double.IsNaN(x) || double.IsNaN(y))
        {
            return x + y;
        }

        ulong xBits = ToBits(x);
        ulong yBits = ToBits(y);
        int hx = (int)(xBits >> 32);
        uint lx = (uint)xBits;
        int hy = (int)(yBits >> 32);
        uint ly = (uint)yBits;
        int ix = hx & 0x7FFFFFFF;
        int iy = hy & 0x7FFFFFFF;

        if ((hx - 0x3FF00000 | (int)lx) == 0)
        {
            // x == 1.0
            return Atan(y);
        }

        int m = ((hy >> 31) & 1) | ((hx >> 30) & 2); // 2*sign(x) + sign(y)

        // When y == ±0
        if ((iy | (int)ly) == 0)
        {
            return m switch
            {
                0 or 1 => y,
                2 => Pi + 0.0,
                _ => -Pi - 0.0,
            };
        }

        // When x == ±0
        if ((ix | (int)lx) == 0)
        {
            return hy < 0 ? -PiOver2 - PiOver2Lo : PiOver2 + PiOver2Lo;
        }

        // When x is infinite
        if (ix == 0x7FF00000)
        {
            if (iy == 0x7FF00000)
            {
                return m switch
                {
                    0 => PiOver4,
                    1 => -PiOver4,
                    2 => 3.0 * PiOver4,
                    _ => -3.0 * PiOver4,
                };
            }

            return m switch
            {
                0 => 0.0,
                1 => -0.0,
                2 => Pi + PiLo,
                _ => -Pi - PiLo,
            };
        }

        // When y is infinite
        if (iy == 0x7FF00000)
        {
            return hy < 0 ? -PiOver2 - PiOver2Lo : PiOver2 + PiOver2Lo;
        }

        int k = (iy - ix) >> 20;
        double z;
        if (k > 60)
        {
            z = PiOver2 + (0.5 * PiLo);
        }
        else if (hx < 0 && k < -60)
        {
            z = 0.0;
        }
        else
        {
            z = Atan(Math.Abs(y / x));
        }

        return m switch
        {
            0 => z,
            1 => -z,
            2 => Pi - (z - PiLo),
            _ => (z - PiLo) - Pi,
        };
    }

    /// <summary>Returns the cube root of <paramref name="x"/>.</summary>
    public static double Cbrt(double x)
    {
        if (!double.IsFinite(x) || x == 0.0)
        {
            return x;
        }

        uint sign = 0;
        double ax = x;
        if (x < 0.0)
        {
            sign = 0x80000000u;
            ax = -x;
        }

        int hx = GetHighWord(ax);
        uint uhx = (uint)hx;
        double t;
        if (uhx < 0x00100000u)
        {
            // subnormal
            t = SetHighWord(0.0, 0x43500000); // 2^54
            t *= ax;
            int th = GetHighWord(t);
            t = SetHighWord(t, (int)(((uint)th / 3u) + CbrtB2));
        }
        else
        {
            t = SetHighWord(0.0, (int)((uhx / 3u) + CbrtB1));
        }

        // One rational step for ~16 bits
        double r = t * t * t;
        t = t * ((ax + ax + r) / (ax + r + r));

        // Second step using fdlibm s_cbrt.c polynomial for ~23 bits
        double r2 = (t * t) / ax;
        double s = CbrtC + (r2 * t);
        t *= CbrtG + (CbrtF / (s + CbrtE + (CbrtD / s)));

        // Final full-precision Halley/Newton iteration with exact split
        t = SetLowWord(t, 0);
        double s2 = t * t;
        double rr = ax / s2;
        double w = t + t;
        rr = (rr - t) / (w + rr);
        t += t * rr;

        return sign != 0 ? -t : t;
    }

    /// <summary>Returns the natural logarithm of the Gamma function, <c>ln(|Γ(x)|)</c>.</summary>
    public static double LogGamma(double x)
    {
        if (double.IsNaN(x))
        {
            return x;
        }

        if (double.IsPositiveInfinity(x))
        {
            return double.PositiveInfinity;
        }

        if (double.IsNegativeInfinity(x))
        {
            return double.PositiveInfinity;
        }

        // Reflection formula for x <= 0
        if (x <= 0.0)
        {
            double floored = Math.Floor(x);
            if (x == floored)
            {
                return double.PositiveInfinity; // poles at 0, -1, -2, ...
            }

            double sinPiX = Math.Abs(SinPi(x));
            return LogPi - Log(sinPiX) - LogGammaPositive(1.0 - x);
        }

        return LogGammaPositive(x);
    }

    private static double LogGammaPositive(double x)
    {
        // Exact zeros at Γ(1) = 1 and Γ(2) = 1
        if (x == 1.0 || x == 2.0)
        {
            return 0.0;
        }

        // Shift small positive arguments up into the Stirling regime [12, +Inf).
        // Accumulate log terms and Stirling evaluation in double-double to eliminate cancellation near Γ(1)=Γ(2)=1.
        (double shiftHi, double shiftLo) = (0.0, 0.0);
        double z = x;
        if (z < 12.0)
        {
            (double prodHi, double prodLo) = (1.0, 0.0);
            while (z < 12.0)
            {
                (prodHi, prodLo) = DdMul(prodHi, prodLo, z, 0.0);
                z += 1.0;
            }

            (shiftHi, shiftLo) = LogDd(prodHi, prodLo);
        }

        (double lnZHi, double lnZLo) = LogDd(z, 0.0);
        (double termHi, double termLo) = DdMul(z - 0.5, 0.0, lnZHi, lnZLo);
        (termHi, termLo) = DdAdd(termHi, termLo, -z, 0.0);
        (termHi, termLo) = DdAdd(termHi, termLo, _halfLog2PiHi, _halfLog2PiLo);

        // Asymptotic Stirling series for z >= 12 (remainder < 1e-18)
        double invZ = 1.0 / z;
        double invZ2 = invZ * invZ;
        double series = invZ * (
            (1.0 / 12.0) + (invZ2 * (
            (-1.0 / 360.0) + (invZ2 * (
            (1.0 / 1260.0) + (invZ2 * (
            (-1.0 / 1680.0) + (invZ2 * (
            (1.0 / 1188.0) + (invZ2 * (
            (-691.0 / 360360.0) + (invZ2 * (
            (1.0 / 156.0) + (invZ2 * (-3617.0 / 122400.0)))))))))))))));

        (termHi, termLo) = DdAdd(termHi, termLo, series, 0.0);
        (termHi, termLo) = DdAdd(termHi, termLo, -shiftHi, -shiftLo);
        return termHi + termLo;
    }

    private static readonly double _halfLog2PiHi = BitConverter.Int64BitsToDouble(0x3FED67F1C864BEB4L);
    private static readonly double _halfLog2PiLo = 1.8744465378052652e-17; // exact remainder of 0.5*ln(2*pi)

    private static (double Hi, double Lo) TwoSum(double a, double b)
    {
        double s = a + b;
        double bb = s - a;
        double e = (a - (s - bb)) + (b - bb);
        return (s, e);
    }

    private static (double Hi, double Lo) TwoProd(double a, double b)
    {
        double p = a * b;
        const double Splitter = 134217729.0; // 2^27 + 1
        double ca = Splitter * a;
        double aHi = ca - (ca - a);
        double aLo = a - aHi;
        double cb = Splitter * b;
        double bHi = cb - (cb - b);
        double bLo = b - bHi;
        double e = ((aHi * bHi) - p) + (aHi * bLo) + (aLo * bHi) + (aLo * bLo);
        return (p, e);
    }

    private static (double Hi, double Lo) DdAdd(double aHi, double aLo, double bHi, double bLo)
    {
        (double s, double e) = TwoSum(aHi, bHi);
        e += aLo + bLo;
        return TwoSum(s, e);
    }

    private static (double Hi, double Lo) DdMul(double aHi, double aLo, double bHi, double bLo)
    {
        (double p, double e) = TwoProd(aHi, bHi);
        e += (aHi * bLo) + (aLo * bHi);
        return TwoSum(p, e);
    }

    private static (double Hi, double Lo) DdRecip(double d)
    {
        double q = 1.0 / d;
        (double pHi, double pLo) = TwoProd(q, d);
        double rem = (1.0 - pHi) - pLo;
        return TwoSum(q, rem / d);
    }

    private static (double Hi, double Lo) LogDd(double xHi, double xLo)
    {
        // High-precision natural log of double-double x = xHi + xLo using 2 Newton steps on exp:
        // y1 = y0 + (x*exp(-y0) - 1) — accurate to ~100 bits via Log + Expm1 refinement!
        // Compute directly with one extra-precision reduction using fdlibm Log:
        double x = xHi + xLo;
        int k = 0;
        double hx = x;
        int hiWord = GetHighWord(hx);
        k += (hiWord >> 20) - 1023;
        hiWord &= 0x000FFFFF;
        int idx = (hiWord + 0x95F64) & 0x100000;
        k += idx >> 20;

        double mHi = ScalePow2(xHi, -k);
        double mLo = ScalePow2(xLo, -k);
        // f = m - 1 in double-double, then atanh series in s = (m-1)/(m+1)
        (double fHi, double fLo) = DdAdd(mHi, mLo, -1.0, 0.0);
        (double sumHi, double sumLo) = DdAdd(mHi, mLo, 1.0, 0.0);
        double inv = 1.0 / (sumHi + sumLo);
        (double sHi, double sLo) = DdMul(fHi, fLo, inv, 0.0);
        // One Newton refinement on division s = f / (m + 1)
        (double remHi, double remLo) = DdMul(sHi, sLo, sumHi, sumLo);
        (remHi, remLo) = DdAdd(fHi, fLo, -remHi, -remLo);
        (double corrHi, double corrLo) = DdMul(remHi, remLo, inv, 0.0);
        (sHi, sLo) = DdAdd(sHi, sLo, corrHi, corrLo);

        (double s2Hi, double s2Lo) = DdMul(sHi, sLo, sHi, sLo);
        // 2 * s * (1 + s^2/3 + s^4/5 + s^6/7 + ... + s^21/21) — |s| <= 0.1716, s^22/23 < 2^-70
        (double accHi, double accLo) = DdRecip(21.0);
        for (int n = 19; n >= 1; n -= 2)
        {
            (accHi, accLo) = DdMul(accHi, accLo, s2Hi, s2Lo);
            (double invNHi, double invNLo) = DdRecip(n);
            (accHi, accLo) = DdAdd(accHi, accLo, invNHi, invNLo);
        }

        (double logMHi, double logMLo) = DdMul(sHi, sLo, accHi, accLo);
        (logMHi, logMLo) = DdMul(logMHi, logMLo, 2.0, 0.0);

        double dk = k;
        (double kLn2Hi, double kLn2Lo) = DdMul(dk, 0.0, Ln2Hi, Ln2Lo);
        return DdAdd(kLn2Hi, kLn2Lo, logMHi, logMLo);
    }

    private static double SinPi(double x)
    {
        // Reduce x mod 2 exactly for reflection formula
        double r = x - (2.0 * Math.Floor(x * 0.5));
        if (r > 1.0)
        {
            r -= 2.0;
        }

        return Sin(r * Pi);
    }

    private static double KernelSin(double x, double y, bool hasTail)
    {
        int ix = GetHighWord(x) & 0x7FFFFFFF;
        if (ix < 0x3E400000)
        {
            // |x| < 2^-27
            return x;
        }

        double z = x * x;
        double v = z * x;
        double r = SinS2 + (z * (SinS3 + (z * (SinS4 + (z * (SinS5 + (z * SinS6)))))));
        if (!hasTail)
        {
            return x + (v * (SinS1 + (z * r)));
        }

        return x - (((z * ((0.5 * y) - (v * r))) - y) - (v * SinS1));
    }

    private static double KernelCos(double x, double y)
    {
        int ix = GetHighWord(x) & 0x7FFFFFFF;
        if (ix < 0x3E400000)
        {
            return 1.0;
        }

        double z = x * x;
        double r = z * (CosC1 + (z * (CosC2 + (z * (CosC3 + (z * (CosC4 + (z * (CosC5 + (z * CosC6))))))))));
        if (ix < 0x3FD33333)
        {
            // |x| < 0.3
            return 1.0 - ((0.5 * z) - ((z * r) - (x * y)));
        }

        double qx = ix > 0x3FE90000 ? 0.28125 : SetHighWord(0.0, ix - 0x00200000);
        double hz = (0.5 * z) - qx;
        double a = 1.0 - qx;
        return a - (hz - ((z * r) - (x * y)));
    }

    private static double KernelTan(double x, double y, int iy)
    {
        int hx = GetHighWord(x);
        int ix = hx & 0x7FFFFFFF;
        if (ix < 0x3E300000)
        {
            // |x| < 2^-28
            if (iy == 1)
            {
                return x;
            }

            return -1.0 / x;
        }

        if (ix >= 0x3FE59428)
        {
            // |x| >= 0.6744
            if (hx < 0)
            {
                x = -x;
                y = -y;
            }

            double z0 = PiOver4 - x;
            double w0 = PiOver2Lo * 0.5 - y;
            x = z0 + w0;
            y = 0.0;
        }

        double z = x * x;
        double w = z * z;
        double r = _tanT[1] + (w * (_tanT[3] + (w * (_tanT[5] + (w * (_tanT[7] + (w * (_tanT[9] + (w * _tanT[11])))))))));
        double v = z * (_tanT[2] + (w * (_tanT[4] + (w * (_tanT[6] + (w * (_tanT[8] + (w * (_tanT[10] + (w * _tanT[12]))))))))));
        double s = z * x;
        double r2 = y + (z * ((s * (r + v)) + y));
        r2 += _tanT[0] * s;
        w = x + r2;

        if (ix >= 0x3FE59428)
        {
            double vv = iy;
            double sign = hx < 0 ? -1.0 : 1.0;
            return sign * (vv - (2.0 * (x - ((w * w / (w + vv)) - r2))));
        }

        if (iy == 1)
        {
            return w;
        }

        z = w;
        z = SetLowWord(z, 0);
        v = r2 - (z - x);
        double t = -1.0 / w;
        double a = t;
        a = SetLowWord(a, 0);
        double b = 1.0 + (a * z);
        return a + (t * (b + (a * v)));
    }

    private static int RemPio2(double x, out double y0, out double y1)
    {
        int hx = GetHighWord(x);
        int ix = hx & 0x7FFFFFFF;

        if (ix <= 0x4002D97C)
        {
            // |x| <= 3*pi/4
            if ((ix & 0xFFFFF) == 0x921FB)
            {
                // near pi/2
            }

            if (hx > 0)
            {
                double z = x - Pio2_1;
                if (ix != 0x3FF921FB)
                {
                    y0 = z - Pio2_1t;
                    y1 = (z - y0) - Pio2_1t;
                }
                else
                {
                    z -= Pio2_2;
                    y0 = z - Pio2_2t;
                    y1 = (z - y0) - Pio2_2t;
                }

                return 1;
            }
            else
            {
                double z = x + Pio2_1;
                if (ix != 0x3FF921FB)
                {
                    y0 = z + Pio2_1t;
                    y1 = (z - y0) + Pio2_1t;
                }
                else
                {
                    z += Pio2_2;
                    y0 = z + Pio2_2t;
                    y1 = (z - y0) + Pio2_2t;
                }

                return -1;
            }
        }

        if (ix <= 0x413921FB)
        {
            // medium size |x| <= 2^19 * pi/2
            double t = Math.Abs(x);
            int n = (int)((t * InvPiOver2) + 0.5);
            double fn = n;
            double r = t - (fn * Pio2_1);
            double w = fn * Pio2_1t;
            int j = ix >> 20;
            y0 = r - w;
            int i = j - ((GetHighWord(y0) >> 20) & 0x7FF);
            if (i > 16)
            {
                t = r;
                w = fn * Pio2_2;
                r = t - w;
                w = (fn * Pio2_2t) - ((t - r) - w);
                y0 = r - w;
                i = j - ((GetHighWord(y0) >> 20) & 0x7FF);
                if (i > 49)
                {
                    t = r;
                    w = fn * Pio2_3;
                    r = t - w;
                    w = (fn * Pio2_3t) - ((t - r) - w);
                    y0 = r - w;
                }
            }

            y1 = (r - y0) - w;
            if (hx < 0)
            {
                y0 = -y0;
                y1 = -y1;
                return -n;
            }

            return n;
        }

        // Large argument: Payne-Hanek exact reduction (fdlibm __kernel_rem_pio2)
        uint lx = GetLowWord(x);
        int e0 = (ix >> 20) - 1046;
        double z0 = SetHighWord(0.0, ix - (e0 << 20));
        z0 = SetLowWord(z0, lx);

        double[] tx = new double[3];
        for (int i = 0; i < 2; i++)
        {
            tx[i] = (int)z0;
            z0 = (z0 - tx[i]) * 16777216.0; // 2^24
        }

        tx[2] = z0;
        int nx = 3;
        while (nx > 1 && tx[nx - 1] == 0.0)
        {
            nx--;
        }

        int nLarge = KernelRemPio2Exact(tx, nx, e0, out y0, out y1);
        if (hx < 0)
        {
            y0 = -y0;
            y1 = -y1;
            return -nLarge;
        }

        return nLarge;
    }

    private static int KernelRemPio2Exact(double[] x, int nx, int e0, out double y0, out double y1)
    {
        const double Two24 = 16777216.0;
        const double TwoN24 = 1.0 / 16777216.0;
        const int Jk = 4;
        const int JzTarget = 2;

        int jx = nx - 1;
        int jv = (e0 - 3) / 24;
        if (jv < 0)
        {
            jv = 0;
        }

        int q0 = e0 - (24 * (jv + 1));

        double[] f = new double[20];
        double[] q = new double[20];
        int[] iq = new int[20];

        int j = jv - jx;
        int m = jx + Jk;
        for (int i = 0; i <= m; i++, j++)
        {
            f[i] = j < 0 ? 0.0 : _twoOverPi[j];
        }

        for (int i = 0; i <= Jk; i++)
        {
            double s = 0.0;
            for (int k = 0; k <= jx; k++)
            {
                s += x[k] * f[jx + i - k];
            }

            q[i] = s;
        }

        int jz = Jk;
        int n;
        for (; ;)
        {
            double fw;
            int i;
            double z = q[jz];
            for (i = 0, j = jz; j > 0; i++, j--)
            {
                fw = (int)(TwoN24 * z);
                iq[i] = (int)(z - (Two24 * fw));
                z = q[j - 1] + fw;
            }

            z = ScalePow2(z, q0);
            z -= 8.0 * Math.Floor(z * 0.125);
            n = (int)z;
            z -= n;
            int ih = 0;
            if (q0 > 0)
            {
                i = iq[jz - 1] >> (24 - q0);
                n += i;
                iq[jz - 1] -= i << (24 - q0);
                ih = iq[jz - 1] >> (23 - q0);
            }
            else if (q0 == 0)
            {
                ih = iq[jz - 1] >> 23;
            }
            else if (z >= 0.5)
            {
                ih = 2;
            }

            if (ih > 0)
            {
                n += 1;
                int carry = 0;
                for (i = 0; i < jz; i++)
                {
                    j = iq[i];
                    if (carry == 0)
                    {
                        if (j != 0)
                        {
                            carry = 1;
                            iq[i] = 0x1000000 - j;
                        }
                    }
                    else
                    {
                        iq[i] = 0xFFFFFF - j;
                    }
                }

                if (q0 > 0)
                {
                    iq[jz - 1] &= q0 switch
                    {
                        1 => 0x7FFFFF,
                        2 => 0x3FFFFF,
                        _ => 0xFFFFFF,
                    };
                }

                if (ih == 2)
                {
                    z = 1.0 - z;
                    if (carry != 0)
                    {
                        z -= ScalePow2(1.0, q0);
                    }
                }
            }

            if (z == 0.0)
            {
                j = 0;
                for (i = jz - 1; i >= Jk; i--)
                {
                    j |= iq[i];
                }

                if (j == 0)
                {
                    int k;
                    for (k = 1; iq[Jk - k] == 0; k++)
                    {
                    }

                    for (i = jz + 1; i <= jz + k; i++)
                    {
                        f[jx + i] = _twoOverPi[jv + i];
                        double s = 0.0;
                        for (j = 0; j <= jx; j++)
                        {
                            s += x[j] * f[jx + i - j];
                        }

                        q[i] = s;
                    }

                    jz += k;
                    continue;
                }
            }

            if (z == 0.0)
            {
                while (jz > 0 && iq[jz - 1] == 0)
                {
                    jz--;
                    q0 -= 24;
                }
            }
            else
            {
                z = ScalePow2(z, -q0);
                if (z >= Two24)
                {
                    fw = (int)(TwoN24 * z);
                    iq[jz] = (int)(z - (Two24 * fw));
                    jz += 1;
                    q0 += 24;
                    iq[jz] = (int)fw;
                }
                else
                {
                    iq[jz] = (int)z;
                }
            }

            fw = ScalePow2(1.0, q0);
            for (i = jz; i >= 0; i--)
            {
                q[i] = fw * iq[i];
                fw *= TwoN24;
            }

            double[] fq = new double[20];
            for (i = jz; i >= 0; i--)
            {
                fw = 0.0;
                for (int k = 0; k <= JzTarget && k <= jz - i; k++)
                {
                    fw += _piOver2Table[k] * q[i + k];
                }

                fq[jz - i] = fw;
            }

            fw = 0.0;
            for (i = jz; i >= 0; i--)
            {
                fw += fq[i];
            }

            y0 = ih == 0 ? fw : -fw;
            fw = fq[0] - fw;
            for (i = 1; i <= jz; i++)
            {
                fw += fq[i];
            }

            y1 = ih == 0 ? fw : -fw;
            return n & 7;
        }
    }

    private static double ScalePow2(double x, int n)
    {
        if (x == 0.0 || !double.IsFinite(x))
        {
            return x;
        }

        while (n > 1023)
        {
            x *= 8.9884656743115795e+307; // 2^1023
            n -= 1023;
        }

        while (n < -1022)
        {
            x *= 2.2250738585072014e-308; // 2^-1022
            n += 1022;
        }

        return x * BitConverter.Int64BitsToDouble(((long)(n + 1023)) << 52);
    }

    private static ulong ToBits(double value)
    {
        return unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
    }

    private static int GetHighWord(double value)
    {
        return (int)(BitConverter.DoubleToInt64Bits(value) >> 32);
    }

    private static uint GetLowWord(double value)
    {
        return unchecked((uint)BitConverter.DoubleToInt64Bits(value));
    }

    private static double SetHighWord(double value, int highWord)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        bits = (bits & 0x00000000FFFFFFFFL) | (((long)highWord) << 32);
        return BitConverter.Int64BitsToDouble(bits);
    }

    private static double SetLowWord(double value, uint lowWord)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        bits = (bits & unchecked((long)0xFFFFFFFF00000000UL)) | lowWord;
        return BitConverter.Int64BitsToDouble(bits);
    }
}
