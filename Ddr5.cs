using System.Text;

namespace KubuniusXmpEditor;

public enum Unit5 { Ps, Ns }

public enum Kind5 { Jedec, Xmp, Expo }

/// <summary>A DDR5 timing stored as a 16-bit little-endian value in ps (or ns for tRFC).</summary>
public sealed record Timing5(string Name, int Offset, Unit5 Unit, string? ImcKey);

/// <summary>One DDR5 profile: JEDEC base, XMP 3.0 profile 1-3 or AMD EXPO profile 1-2.</summary>
public sealed class Profile5
{
    public required string Title { get; init; }
    public required Kind5 Kind { get; init; }
    public int Index { get; init; }
    public required int TckOff { get; init; }
    public int? ClOff { get; init; }
    public IReadOnlyList<(string Name, int Off)> Voltages { get; init; } = Array.Empty<(string, int)>();
    public required IReadOnlyList<Timing5> Timings { get; init; }

    private static Timing5 T(string n, int o, string? imc, Unit5 u = Unit5.Ps) => new(n, o, u, imc);

    /// <summary>JEDEC DDR5 SPD base configuration (JESD400-5).</summary>
    public static Profile5 Jedec { get; } = new()
    {
        Title = "SPD",
        Kind = Kind5.Jedec,
        TckOff = 20,
        ClOff = 24,
        Timings = new[]
        {
            T("tCL", 30, "tCL"), T("tRCD", 32, "tRCD"), T("tRP", 34, "tRP"), T("tRAS", 36, "tRAS"),
            T("tRC", 38, "tRC"), T("tWR", 40, "tWR"),
            T("tRFC1", 42, "tRFC1", Unit5.Ns), T("tRFC2", 44, "tRFC2", Unit5.Ns), T("tRFCsb", 46, null, Unit5.Ns),
            T("tRRD_L", 70, "tRRDL"), T("tCCD_L", 73, "tCCDL"), T("tCCD_L_WR", 76, null), T("tCCD_L_WR2", 79, null),
            T("tFAW", 82, "tFAW"), T("tCCD_L_WTR", 85, "tWRRD_sg"), T("tCCD_S_WTR", 88, "tWRRD_dg"), T("tRTP", 91, "tRTP"),
        },
    };

    /// <summary>Intel XMP 3.0 profile 1-3 (64 bytes each from 0x2C0, CRC in the last two bytes).</summary>
    public static Profile5 Xmp(int p)
    {
        int b = Ddr5.XmpProfileBase(p);
        return new Profile5
        {
            Title = $"XMP {p}",
            Kind = Kind5.Xmp,
            Index = p,
            TckOff = b + 5,
            ClOff = b + 7,
            Voltages = new[] { ("VDD", b + 1), ("VDDQ", b + 2), ("VPP", b + 0), ("VMEMCTRL", b + 4) },
            Timings = new[]
            {
                T("tCL", b + 13, "tCL"), T("tRCD", b + 15, "tRCD"), T("tRP", b + 17, "tRP"), T("tRAS", b + 19, "tRAS"),
                T("tRC", b + 21, "tRC"), T("tWR", b + 23, "tWR"),
                T("tRFC1", b + 25, "tRFC1", Unit5.Ns), T("tRFC2", b + 27, "tRFC2", Unit5.Ns), T("tRFCsb", b + 29, null, Unit5.Ns),
                T("tRRD_L", b + 31, "tRRDL"), T("tCCD_L", b + 46, "tCCDL"), T("tCCD_L_WR", b + 34, null), T("tCCD_L_WR2", b + 37, null),
                T("tFAW", b + 52, "tFAW"), T("tCCD_L_WTR", b + 40, "tWRRD_sg"), T("tCCD_S_WTR", b + 43, "tWRRD_dg"), T("tRTP", b + 49, "tRTP"),
            },
        };
    }

    /// <summary>AMD EXPO profile 1-2 (40 bytes each from 0x34A; block CRC at 0x3BE).</summary>
    public static Profile5 Expo(int p)
    {
        int b = Ddr5.ExpoBase + 0x0A + (p - 1) * 0x28;
        return new Profile5
        {
            Title = $"EXPO {p}",
            Kind = Kind5.Expo,
            Index = p,
            TckOff = b + 4,
            Voltages = new[] { ("VDD", b + 0), ("VDDQ", b + 1), ("VPP", b + 2) },
            Timings = new[]
            {
                T("tCL", b + 6, "tCL"), T("tRCD", b + 8, "tRCD"), T("tRP", b + 10, "tRP"), T("tRAS", b + 12, "tRAS"),
                T("tRC", b + 14, "tRC"), T("tWR", b + 16, "tWR"),
                T("tRFC1", b + 18, "tRFC1", Unit5.Ns), T("tRFC2", b + 20, "tRFC2", Unit5.Ns), T("tRFCsb", b + 22, null, Unit5.Ns),
                T("tRRD_L", b + 24, "tRRDL"), T("tCCD_L", b + 26, "tCCDL"), T("tCCD_L_WR", b + 28, null), T("tCCD_L_WR2", b + 30, null),
                T("tFAW", b + 32, "tFAW"), T("tCCD_L_WTR", b + 34, "tWRRD_sg"), T("tCCD_S_WTR", b + 36, "tWRRD_dg"), T("tRTP", b + 38, "tRTP"),
            },
        };
    }
}

/// <summary>DDR5 SPD (1024 bytes) helpers: XMP 3.0 + EXPO headers, CRCs, tick rounding, voltages.</summary>
public static class Ddr5
{
    public const int Size = 1024;
    public const byte DeviceType = 0x12;
    public const int XmpHeader = 0x280, XmpEnable = 0x283;
    public const int ExpoBase = 0x340, ExpoEnable = 0x345;
    public const int PartAddr = 521, PartLen = 30;

    public static bool IsDdr5(byte[] d) => d.Length >= Size && d[2] == DeviceType;

    public static int XmpProfileBase(int p) => 0x2C0 + (p - 1) * 0x40;

    public static int Word(byte[] d, int o) => d[o] | (d[o + 1] << 8);

    public static void SetWord(byte[] d, int o, int v)
    {
        v = Math.Clamp(v, 0, 0xFFFF);
        d[o] = (byte)(v & 0xFF);
        d[o + 1] = (byte)(v >> 8);
    }

    public static int TimePs(byte[] d, Timing5 t) => Word(d, t.Offset) * (t.Unit == Unit5.Ns ? 1000 : 1);

    /// <summary>JEDEC DDR5 rounding: nCK = truncate((t × 0.997 / tCK) + 1), computed in 1/1000 steps.</summary>
    public static int Ticks(long tPs, int tckPs)
    {
        if (tckPs <= 0 || tPs <= 0) return 0;
        long scaled = tPs * 997 / tckPs;
        return (int)((scaled + 1000) / 1000);
    }

    public static void SetTicks(byte[] d, Timing5 t, int tckPs, int n)
    {
        if (tckPs <= 0) return;
        if (n <= 0) { SetWord(d, t.Offset, 0); return; }

        if (t.Unit == Unit5.Ps)
        {
            SetWord(d, t.Offset, (int)Math.Min((long)n * tckPs, 0xFFFF));
            return;
        }

        // ns field (tRFC): 1 ns is longer than one clock, so not every cycle count is reachable.
        // Take the smallest whole-ns value giving at least n cycles (exact whenever possible).
        long lo = Math.Max(1, (long)(n - 1) * tckPs / 1000);
        long hi = (long)(n + 1) * tckPs / 1000 + 2;
        for (long v = lo; v <= hi && v <= 0xFFFF; v++)
        {
            if (Ticks(v * 1000, tckPs) >= n) { SetWord(d, t.Offset, (int)v); return; }
        }
        SetWord(d, t.Offset, (int)Math.Min(hi, 0xFFFF));
    }

    // ---- CAS latencies: CL 20..98, even values only, bit = (CL - 20) / 2 --------------------
    public const int ClCount = 40;
    public static int ClValue(int i) => 20 + i * 2;

    public static bool ClSupported(byte[] d, int clOff, int i) => ((d[clOff + i / 8] >> (i % 8)) & 1) != 0;

    public static void SetCl(byte[] d, int clOff, int i, bool on)
    {
        int a = clOff + i / 8, m = 1 << (i % 8);
        d[a] = on ? (byte)(d[a] | m) : (byte)(d[a] & ~m);
    }

    // ---- voltages: bits 7:5 = whole volts, bits 4:0 = 0.05 V steps (stored in 0.01 V units) ----
    public static int GetVoltage(byte b) => (b >> 5) * 100 + (b & 0x1F) * 5;

    public static byte EncodeVoltage(int centi)
    {
        centi = Math.Clamp(centi, 0, 7 * 100 + 31 * 5);
        int ones = Math.Min(centi / 100, 7);
        int frac = Math.Min((centi - ones * 100) / 5, 31);
        return (byte)((ones << 5) | frac);
    }

    // ---- XMP 3.0 / EXPO headers -----------------------------------------------------------
    public static bool HasXmp(byte[] d) => d[XmpHeader] == 0x0C && d[XmpHeader + 1] == 0x4A;

    public static bool HasExpo(byte[] d)
        => d[ExpoBase] == (byte)'E' && d[ExpoBase + 1] == (byte)'X' && d[ExpoBase + 2] == (byte)'P' && d[ExpoBase + 3] == (byte)'O';

    public static bool ProfileEnabled(byte[] d, Profile5 p) => p.Kind switch
    {
        Kind5.Jedec => true,
        Kind5.Xmp => HasXmp(d) && (d[XmpEnable] & (1 << (p.Index - 1))) != 0 && !(p.Index == 3 && HasExpo(d)),
        _ => HasExpo(d) && (d[ExpoEnable] & (1 << (p.Index - 1))) != 0,
    };

    /// <summary>XMP profile 3 shares its bytes with the EXPO block.</summary>
    public static bool CanToggle(byte[] d, Profile5 p) => !(p.Kind == Kind5.Xmp && p.Index == 3 && HasExpo(d));

    public static void SetProfileEnabled(byte[] d, Profile5 p, bool on)
    {
        if (p.Kind == Kind5.Xmp)
        {
            if (on && !HasXmp(d))
            {
                d[XmpHeader] = 0x0C; d[XmpHeader + 1] = 0x4A; d[XmpHeader + 2] = 0x30;
            }
            int m = 1 << (p.Index - 1);
            d[XmpEnable] = on ? (byte)(d[XmpEnable] | m) : (byte)(d[XmpEnable] & ~m);
        }
        else if (p.Kind == Kind5.Expo)
        {
            if (on && !HasExpo(d))
            {
                Array.Clear(d, ExpoBase, 0x80);
                Encoding.ASCII.GetBytes("EXPO").CopyTo(d, ExpoBase);
                d[ExpoBase + 4] = 0x10;
                d[XmpEnable] &= 0xFB;            // XMP profile 3 lives in the same bytes
            }
            int m = 1 << (p.Index - 1);
            d[ExpoEnable] = on ? (byte)(d[ExpoEnable] | m) : (byte)(d[ExpoEnable] & ~m);
        }
    }

    // ---- CRCs (CRC-16/XMODEM, stored little-endian) --------------------------------------
    public static (int stored, int calc) CrcState(byte[] d, int start, int len)
        => (Word(d, start + len), Spd.Crc16(d, start, len));

    private static void WriteCrc(byte[] d, int start, int len)
    {
        int c = Spd.Crc16(d, start, len);
        d[start + len] = (byte)(c & 0xFF);
        d[start + len + 1] = (byte)(c >> 8);
    }

    public static void FixCrc(byte[] d)
    {
        WriteCrc(d, 0, 510);
        bool expo = HasExpo(d);
        if (HasXmp(d))
        {
            WriteCrc(d, XmpHeader, 62);
            for (int p = 1; p <= 3; p++)
            {
                if (p == 3 && expo) continue;
                WriteCrc(d, XmpProfileBase(p), 62);
            }
        }
        if (expo) WriteCrc(d, ExpoBase, 0x7E);
    }

    // ---- applying controller timings ------------------------------------------------------
    public static List<string> ApplyTimings(byte[] d, Profile5 to, double dataRate, IReadOnlyDictionary<string, int> ticks)
    {
        var applied = new List<string>();
        int tck = (int)Math.Round(2_000_000.0 / dataRate);
        SetWord(d, to.TckOff, tck);

        foreach (var t in to.Timings)
        {
            if (t.ImcKey is null || !ticks.TryGetValue(t.ImcKey, out int n) || n <= 0) continue;
            SetTicks(d, t, tck, n);
            applied.Add(t.Name);
        }

        if (to.ClOff is int clOff && ticks.TryGetValue("tCL", out int cl) && cl >= 20 && cl <= 98 && cl % 2 == 0)
            SetCl(d, clOff, (cl - 20) / 2, true);
        return applied;
    }

    public static string GetPart(byte[] d) => Encoding.ASCII.GetString(d, PartAddr, PartLen).TrimEnd(' ', '\0');

    public static void SetPart(byte[] d, string s)
    {
        for (int i = 0; i < PartLen; i++)
        {
            char c = i < s.Length ? s[i] : ' ';
            d[PartAddr + i] = c >= 0x20 && c < 0x7F ? (byte)c : (byte)'?';
        }
    }
}
