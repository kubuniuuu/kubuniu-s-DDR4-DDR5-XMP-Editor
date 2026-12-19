using System.Globalization;
using System.Text;

namespace KubuniusXmpEditor;

public enum FieldKind { Byte, Word, Nibble12 }

/// <summary>A timing value stored in MTB units (125 ps) – 8, 12 or 16 bits wide.</summary>
public sealed class MtbField
{
    public FieldKind Kind { get; }
    public int Lsb { get; }
    public int Ext { get; }
    public bool HighNibble { get; }

    private MtbField(FieldKind kind, int lsb, int ext, bool highNibble)
    {
        Kind = kind; Lsb = lsb; Ext = ext; HighNibble = highNibble;
    }

    public static MtbField Byte(int addr) => new(FieldKind.Byte, addr, -1, false);
    public static MtbField Word(int lsb, int msb) => new(FieldKind.Word, lsb, msb, false);
    public static MtbField Nibble(int lsb, int nibbleAddr, bool high) => new(FieldKind.Nibble12, lsb, nibbleAddr, high);

    public int Max => Kind switch
    {
        FieldKind.Byte => 0xFF,
        FieldKind.Word => 0xFFFF,
        _ => 0xFFF,
    };

    public int Get(byte[] d) => Kind switch
    {
        FieldKind.Byte => d[Lsb],
        FieldKind.Word => d[Lsb] | (d[Ext] << 8),
        _ => d[Lsb] | (((HighNibble ? d[Ext] >> 4 : d[Ext]) & 0x0F) << 8),
    };

    public void Set(byte[] d, int v)
    {
        v = Math.Clamp(v, 0, Max);
        d[Lsb] = (byte)(v & 0xFF);
        switch (Kind)
        {
            case FieldKind.Word:
                d[Ext] = (byte)((v >> 8) & 0xFF);
                break;
            case FieldKind.Nibble12:
                int hi = (v >> 8) & 0x0F;
                d[Ext] = HighNibble
                    ? (byte)((d[Ext] & 0x0F) | (hi << 4))
                    : (byte)((d[Ext] & 0xF0) | hi);
                break;
        }
    }
}

public sealed record TimingDef(string Name, MtbField Mtb, int? Fine);

/// <summary>Where a profile (JEDEC SPD or XMP 1/2) keeps its data inside the 512-byte DDR4 SPD.</summary>
public sealed class ProfileLayout
{
    public required bool IsXmp { get; init; }
    public required MtbField Tck { get; init; }
    public required int TckFine { get; init; }
    public required int ClStart { get; init; }
    public int? VoltageAddr { get; init; }
    public required IReadOnlyList<TimingDef> Timings { get; init; }

    /// <summary>JEDEC DDR4 SPD, bytes 18-45 + fine offsets 117-125.</summary>
    public static ProfileLayout Spd { get; } = new()
    {
        IsXmp = false,
        Tck = MtbField.Byte(18),
        TckFine = 125,
        ClStart = 20,
        Timings = new[]
        {
            new TimingDef("tCL",   MtbField.Byte(24), 123),
            new TimingDef("tRCD",  MtbField.Byte(25), 122),
            new TimingDef("tRP",   MtbField.Byte(26), 121),
            new TimingDef("tRAS",  MtbField.Nibble(28, 27, false), null),
            new TimingDef("tRC",   MtbField.Nibble(29, 27, true), 120),
            new TimingDef("tRFC1", MtbField.Word(30, 31), null),
            new TimingDef("tRFC2", MtbField.Word(32, 33), null),
            new TimingDef("tRFC4", MtbField.Word(34, 35), null),
            new TimingDef("tRRDS", MtbField.Byte(38), 119),
            new TimingDef("tRRDL", MtbField.Byte(39), 118),
            new TimingDef("tFAW",  MtbField.Nibble(37, 36, false), null),
            new TimingDef("tWR",   MtbField.Nibble(42, 41, false), null),
            new TimingDef("tWTRS", MtbField.Nibble(44, 43, false), null),
            new TimingDef("tWTRL", MtbField.Nibble(45, 43, true), null),
            new TimingDef("tCCDL", MtbField.Byte(40), 117),
        },
    };

    /// <summary>Intel XMP 2.0 profile: profile 1 at 0x189, profile 2 at 0x1B8 (47 bytes each).</summary>
    public static ProfileLayout Xmp(int index)
    {
        int b = index == 1 ? 0x189 : 0x1B8;
        return new ProfileLayout
        {
            IsXmp = true,
            VoltageAddr = b + 0,
            Tck = MtbField.Byte(b + 3),
            TckFine = b + 44,
            ClStart = b + 4,
            Timings = new[]
            {
                new TimingDef("tCL",   MtbField.Byte(b + 8), b + 43),
                new TimingDef("tRCD",  MtbField.Byte(b + 9), b + 42),
                new TimingDef("tRP",   MtbField.Byte(b + 10), b + 41),
                new TimingDef("tRAS",  MtbField.Nibble(b + 12, b + 11, false), null),
                new TimingDef("tRC",   MtbField.Nibble(b + 13, b + 11, true), b + 40),
                new TimingDef("tRFC1", MtbField.Word(b + 14, b + 15), null),
                new TimingDef("tRFC2", MtbField.Word(b + 16, b + 17), null),
                new TimingDef("tRFC4", MtbField.Word(b + 18, b + 19), null),
                new TimingDef("tRRDS", MtbField.Byte(b + 22), b + 39),
                new TimingDef("tRRDL", MtbField.Byte(b + 23), b + 38),
                new TimingDef("tFAW",  MtbField.Nibble(b + 21, b + 20, false), null),
            },
        };
    }
}

public static class Spd
{
    public const int Size = 512;
    public const int MtbPs = 125;
    public const int XmpId0 = 0x180, XmpId1 = 0x181, XmpEnable = 0x182, XmpRevision = 0x183;
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---- time helpers -------------------------------------------------------
    public static int TimePs(byte[] d, MtbField mtb, int? fine)
        => mtb.Get(d) * MtbPs + (fine is int f ? (sbyte)d[f] : 0);

    /// <summary>Stores a time in ps: MTB rounded up, the remainder (-124..0) goes to the fine offset.</summary>
    public static void SetTimePs(byte[] d, MtbField mtb, int? fine, long ps)
    {
        if (ps < 0) ps = 0;
        long m = (ps + MtbPs - 1) / MtbPs;
        if (m > mtb.Max) m = mtb.Max;
        mtb.Set(d, (int)m);
        if (fine is int f)
        {
            long rest = ps - m * MtbPs;
            d[f] = unchecked((byte)(sbyte)Math.Clamp(rest, -128, 127));
        }
    }

    /// <summary>
    /// Stores a timing so it reads back as exactly <paramref name="ticks"/> cycles at <paramref name="tckPs"/>.
    /// With a fine offset the time is exact (ticks × tCK); without one the MTB value is chosen
    /// so that ceil(MTB × 125 / tCK) == ticks.
    /// </summary>
    public static void SetTicks(byte[] d, MtbField mtb, int? fine, int tckPs, int ticks)
    {
        if (tckPs <= 0) return;
        long want = (long)Math.Max(ticks, 0) * tckPs;
        if (fine is not null || ticks <= 0)
        {
            SetTimePs(d, mtb, fine, want);
            return;
        }
        long m = want / MtbPs;
        if (m * MtbPs <= (long)(ticks - 1) * tckPs) m++;
        mtb.Set(d, (int)Math.Min(m, mtb.Max));
    }

    /// <summary>Writes timings read from the memory controller into a profile. Returns the names applied.</summary>
    public static List<string> ApplyTimings(byte[] d, ProfileLayout to, double dataRate, IReadOnlyDictionary<string, int> ticks)
    {
        var applied = new List<string>();
        int tck = (int)Math.Round(2_000_000.0 / dataRate);
        SetTimePs(d, to.Tck, to.TckFine, tck);
        tck = TimePs(d, to.Tck, to.TckFine);

        foreach (var def in to.Timings)
        {
            if (!ticks.TryGetValue(def.Name, out int t) || t <= 0) continue;
            SetTicks(d, def.Mtb, def.Fine, tck, t);
            applied.Add(def.Name);
        }

        if (ticks.TryGetValue("tCL", out int cl) && cl >= 7 && cl <= 30)
        {
            int i = cl - 7;
            d[to.ClStart + i / 8] |= (byte)(1 << (i % 8));
        }
        if (to.VoltageAddr is int va && d[va] == 0) d[va] = EncodeVoltage(120);
        return applied;
    }

    public static void CopyProfile(byte[] d, ProfileLayout from, ProfileLayout to)
    {
        SetTimePs(d, to.Tck, to.TckFine, TimePs(d, from.Tck, from.TckFine));
        for (int i = 0; i < 4; i++) d[to.ClStart + i] = d[from.ClStart + i];
        foreach (var t in to.Timings)
        {
            var src = from.Timings.FirstOrDefault(x => x.Name == t.Name);
            if (src is null) continue;
            SetTimePs(d, t.Mtb, t.Fine, TimePs(d, src.Mtb, src.Fine));
        }
        if (to.VoltageAddr is int tv)
        {
            if (from.VoltageAddr is int fv) d[tv] = d[fv];
            else if (d[tv] == 0) d[tv] = EncodeVoltage(120);
        }
    }

    // ---- XMP header -----------------------------------------------------------
    public static bool HasXmpHeader(byte[] d) => d[XmpId0] == 0x0C && d[XmpId1] == 0x4A;

    public static bool XmpEnabled(byte[] d, int profile)
        => HasXmpHeader(d) && (d[XmpEnable] & (1 << (profile - 1))) != 0;

    public static void SetXmpEnabled(byte[] d, int profile, bool on)
    {
        if (on)
        {
            if (!HasXmpHeader(d)) { d[XmpId0] = 0x0C; d[XmpId1] = 0x4A; }
            if (d[XmpRevision] == 0) d[XmpRevision] = 0x20;
        }
        int m = 1 << (profile - 1);
        d[XmpEnable] = on ? (byte)(d[XmpEnable] | m) : (byte)(d[XmpEnable] & ~m);
    }

    /// <summary>XMP voltage byte: bit 7 = 1.00 V, bits 6-0 = 0.01 V. Returned in 0.01 V units.</summary>
    public static int GetVoltage(byte b) => ((b >> 7) & 1) * 100 + (b & 0x7F);

    public static byte EncodeVoltage(int hundredths)
    {
        hundredths = Math.Clamp(hundredths, 0, 227);
        return hundredths >= 100 ? (byte)(0x80 | (hundredths - 100)) : (byte)hundredths;
    }

    // ---- CRC (JEDEC CRC16, poly 0x1021) -----------------------------------------
    public static int Crc16(byte[] d, int start, int count)
    {
        int crc = 0;
        for (int i = start; i < start + count; i++)
        {
            crc ^= d[i] << 8;
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1;
            crc &= 0xFFFF;
        }
        return crc;
    }

    public static int StoredCrc(byte[] d, int addr) => d[addr] | (d[addr + 1] << 8);

    public static void FixCrc(byte[] d)
    {
        int c0 = Crc16(d, 0, 126);
        d[126] = (byte)(c0 & 0xFF); d[127] = (byte)(c0 >> 8);
        int c1 = Crc16(d, 128, 126);
        d[254] = (byte)(c1 & 0xFF); d[255] = (byte)(c1 >> 8);
    }

    // ---- module info ----------------------------------------------------------
    public const int PartAddr = 329, PartLen = 20;

    public static string GetPart(byte[] d)
        => Encoding.ASCII.GetString(d, PartAddr, PartLen).TrimEnd(' ', '\0');

    public static void SetPart(byte[] d, string s)
    {
        for (int i = 0; i < PartLen; i++)
        {
            char c = i < s.Length ? s[i] : ' ';
            d[PartAddr + i] = c >= 0x20 && c < 0x7F ? (byte)c : (byte)'?';
        }
    }

    private static readonly Dictionary<int, string> Vendors = new()
    {
        [0x00AD] = "SK Hynix",
        [0x00CE] = "Samsung",
        [0x002C] = "Micron",
        [0x0198] = "Kingston",
        [0x059B] = "Crucial",
        [0x04CD] = "G.Skill",
        [0x029E] = "Corsair",
        [0x04CB] = "ADATA",
        [0x04EF] = "Team Group",
        [0x030B] = "Nanya",
    };

    public static string Vendor(byte cont, byte code)
    {
        string hex = $"0x{cont:X2}{code:X2}";
        if (cont == 0 && code == 0) return "— (" + hex + ")";
        return Vendors.TryGetValue(((cont & 0x7F) << 8) | code, out var n) ? $"{n} ({hex})" : hex;
    }
}
