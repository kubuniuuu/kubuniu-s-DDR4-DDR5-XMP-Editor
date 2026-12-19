using System.Runtime.Intrinsics.X86;
using System.Text;

namespace KubuniusXmpEditor;

/// <summary>Timings of one memory channel, in clock cycles (tCK).</summary>
public sealed class ImcChannel
{
    public required string Name { get; init; }
    public Dictionary<string, int> Ticks { get; } = new();
}

public sealed class ImcResult
{
    public string Cpu { get; set; } = "";
    public string Controller { get; set; } = "";
    public string MemoryType { get; set; } = "DDR4";
    /// <summary>Data rate in MT/s (2 × memory clock).</summary>
    public double DataRate { get; set; }
    public string CommandRate { get; set; } = "—";
    public List<ImcChannel> Channels { get; } = new();
    public List<string> Notes { get; } = new();
}

/// <summary>
/// Reads the timings the memory controller is running right now (as set by the BIOS)
/// through PawnIO: IntelMCHBAR on Intel, AMDFamily17 (SMN) on AMD Ryzen.
/// Register layouts: Intel datasheets vol. 2, memtest86+ and nwinfo; AMD: UMC registers as used by ZenTimings / ryzen_smu.
/// </summary>
public static class ImcReader
{
    /// <summary>Display order; names that match the editor rows can be applied to SPD / XMP.</summary>
    public static readonly string[] Order =
    {
        "tCL", "tRCD", "tRCDWR", "tRP", "tRAS", "tRC", "tRFC1", "tRFC2", "tRFC4",
        "tRRDS", "tRRDL", "tFAW", "tWR", "tWTRS", "tWTRL", "tCCDL", "tCWL", "tRTP", "tREFI",
        "tWRPRE", "tWRRD_sg", "tWRRD_dg",
    };

    private enum IntelGen { Skl, Icl, Tgl, Adl }

    /// <summary>PawnIO module needed on this CPU, or null if the vendor is not supported.</summary>
    public static string? RequiredModule()
    {
        if (!X86Base.IsSupported) return null;
        return CpuInfo().vendor switch
        {
            "GenuineIntel" => "IntelMCHBAR",
            "AuthenticAMD" => "AMDFamily17",
            _ => null,
        };
    }

    public static ImcResult Read()
    {
        if (!X86Base.IsSupported) throw new PawnIoException("This is not an x86 CPU.");
        var (vendor, family, model, brand) = CpuInfo();

        var r = vendor switch
        {
            "GenuineIntel" => ReadIntel(family, model),
            "AuthenticAMD" => ReadAmd(family, model),
            _ => throw new PawnIoException($"Unsupported CPU vendor: {vendor}"),
        };
        r.Cpu = $"{brand} (family 0x{family:X}, model 0x{model:X2})";
        return r;
    }

    // ---------------------------------------------------------------------------------------
    // CPU detection
    // ---------------------------------------------------------------------------------------
    private static (string vendor, int family, int model, string brand) CpuInfo()
    {
        var l0 = X86Base.CpuId(0, 0);
        var vb = new byte[12];
        BitConverter.GetBytes(l0.Ebx).CopyTo(vb, 0);
        BitConverter.GetBytes(l0.Edx).CopyTo(vb, 4);
        BitConverter.GetBytes(l0.Ecx).CopyTo(vb, 8);
        string vendor = Encoding.ASCII.GetString(vb);

        int eax = X86Base.CpuId(1, 0).Eax;
        int baseFam = (eax >> 8) & 0xF;
        int family = baseFam == 0xF ? baseFam + ((eax >> 20) & 0xFF) : baseFam;
        int model = ((eax >> 4) & 0xF) | (baseFam is 0x6 or 0xF ? (eax >> 12) & 0xF0 : 0);

        var sb = new StringBuilder();
        if ((uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax >= 0x80000004)
        {
            for (int leaf = 0; leaf < 3; leaf++)
            {
                var b = X86Base.CpuId(unchecked((int)0x80000002) + leaf, 0);
                foreach (int v in new[] { b.Eax, b.Ebx, b.Ecx, b.Edx })
                    sb.Append(Encoding.ASCII.GetString(BitConverter.GetBytes(v)));
            }
        }
        string brand = sb.ToString().Replace("\0", "").Trim();
        return (vendor, family, model, brand.Length > 0 ? brand : vendor);
    }

    private static IntelGen? IntelGeneration(int family, int model)
    {
        if (family != 6) return null;
        return model switch
        {
            0x4E or 0x5E or 0x8E or 0x9E or 0xA5 or 0xA6 => IntelGen.Skl,   // 6th–10th gen (Skylake … Comet Lake)
            0x7D or 0x7E or 0xA7 => IntelGen.Icl,                           // Ice Lake, Rocket Lake (11th gen desktop)
            0x8C or 0x8D => IntelGen.Tgl,                                   // Tiger Lake
            0x97 or 0x9A or 0xB7 or 0xBA or 0xBF => IntelGen.Adl,           // 12th–14th gen (Alder / Raptor Lake)
            _ => null,
        };
    }

    // ---------------------------------------------------------------------------------------
    // Intel (MCHBAR)
    // ---------------------------------------------------------------------------------------
    private static ImcResult ReadIntel(int family, int model)
    {
        var gen = IntelGeneration(family, model)
            ?? throw new PawnIoException(
                $"This Intel CPU (family {family}, model 0x{model:X2}) is not supported.\n" +
                "Supported: 6th–10th gen (Skylake – Comet Lake), 11th gen (Ice / Rocket / Tiger Lake), 12th–14th gen (Alder / Raptor Lake).");

        using var io = PawnIo.Open("IntelMCHBAR");
        uint R32(int off) => (uint)io.Execute("ioctl_read_dword", (ulong)off);
        ulong R64(int off) => io.Execute("ioctl_read_qword", (ulong)off);

        var r = new ImcResult();
        switch (gen)
        {
            case IntelGen.Skl: ReadSkl(r, R32); break;
            case IntelGen.Icl: ReadIcl(r, R32, R64); break;
            case IntelGen.Tgl: ReadTglAdl(r, R32, R64, adl: false); break;
            case IntelGen.Adl: ReadTglAdl(r, R32, R64, adl: true); break;
        }
        if (r.Channels.Count == 0) throw new PawnIoException("No populated memory channel was found.");
        return r;
    }

    private static int Bits(ulong v, int lo, int count) => (int)((v >> lo) & ((1UL << count) - 1));

    /// <summary>6th–10th gen: channel registers at 0x4000 + ch × 0x400.</summary>
    private static void ReadSkl(ImcResult r, Func<int, uint> r32)
    {
        r.Controller = "Intel 6th–10th gen (Skylake / Kaby / Coffee / Comet Lake)";

        // SA_PERF_STATUS: bits 6:0 DRAM ratio, bit 7 = 100 MHz reference (else 133.33). Ratio × ref = data rate.
        uint sa = r32(0x5918);
        int ratio = (int)(sa & 0x7F);
        r.DataRate = (sa & 0x80) != 0 ? ratio * 100.0 : ratio * 133.34;
        r.Notes.Add("Frequency assumes a 100 MHz BCLK – correct it below if you run a different BCLK.");

        for (int ch = 0; ch < 2; ch++)
        {
            if ((r32(0x500C + ch * 4) & 0x003F003F) == 0) continue;
            int b = ch * 0x400;
            uint pre = r32(b + 0x4000);
            uint gs = r32(b + 0x401C);
            uint odt = r32(b + 0x4070);
            uint rftp = r32(b + 0x423C);

            if ((gs & 3) != 0) r.MemoryType = (gs & 3) switch { 1 => "DDR3", 2 => "LPDDR3", _ => "?" };
            r.CommandRate = CmdRate(Bits(gs, 2, 2));

            var c = new ImcChannel { Name = ch == 0 ? "Channel A" : "Channel B" };
            int tRP = Bits(pre, 0, 6), tRAS = Bits(pre, 8, 7), tCWL = Bits(odt, 21, 5), tWRPRE = Bits(pre, 24, 7);
            c.Ticks["tCL"] = Bits(odt, 16, 5);
            c.Ticks["tRCD"] = tRP;                      // SKL uses one field for tRCD and tRP
            c.Ticks["tRP"] = tRP;
            c.Ticks["tRAS"] = tRAS;
            c.Ticks["tRC"] = tRAS + tRP;
            c.Ticks["tRFC1"] = Bits(rftp, 16, 10);
            c.Ticks["tREFI"] = Bits(rftp, 0, 16);
            c.Ticks["tCWL"] = tCWL;
            c.Ticks["tRTP"] = Bits(pre, 16, 4);
            c.Ticks["tWRPRE"] = tWRPRE;
            if (tWRPRE - tCWL - 4 > 0) c.Ticks["tWR"] = tWRPRE - tCWL - 4;
            r.Channels.Add(c);
        }
        r.Notes.Add("tRCD = tRP on this platform (one register field). tWR derived as tWRPRE − tCWL − 4.");
        r.Notes.Add("tRRD, tFAW, tWTR and tCCD_L are not documented for this generation, so they are not read.");
    }

    /// <summary>Ice Lake / Rocket Lake: same layout base as SKL, different fields.</summary>
    private static void ReadIcl(ImcResult r, Func<int, uint> r32, Func<int, ulong> r64)
    {
        r.Controller = "Intel 11th gen (Ice Lake / Rocket Lake)";
        double bclk = Bclk(r64);
        uint bios = r32(0x5E04);
        double mclk = (bios & 0xFF) * bclk;
        if ((bios & 0x10000) != 0) mclk *= 2;
        if ((bios & 0xF00) == 0) mclk *= 133.34 / 100.0;
        r.DataRate = mclk * 2;

        for (int ch = 0; ch < 2; ch++)
        {
            if ((r32(0x500C + ch * 4) & 0x007F007F) == 0) continue;
            int b = ch * 0x400;
            uint pre = r32(b + 0x4000);
            uint odt = r32(b + 0x4070);
            var c = new ImcChannel { Name = ch == 0 ? "Channel A" : "Channel B" };
            int tRP = Bits(pre, 0, 6), tRAS = Bits(pre, 9, 7);
            c.Ticks["tCL"] = Bits(odt, 16, 5);
            c.Ticks["tRCD"] = tRP;
            c.Ticks["tRP"] = tRP;
            c.Ticks["tRAS"] = tRAS;
            c.Ticks["tRC"] = tRAS + tRP;
            r.Channels.Add(c);
        }
        r.Notes.Add("Only primary timings (tCL, tRCD, tRP, tRAS) are read on this generation.");
    }

    /// <summary>Tiger Lake and 12th–14th gen: two memory controllers at 0x0 / 0x10000, channel registers at 0xE000.</summary>
    private static void ReadTglAdl(ImcResult r, Func<int, uint> r32, Func<int, ulong> r64, bool adl)
    {
        r.Controller = adl ? "Intel 12th–14th gen (Alder / Raptor Lake)" : "Intel 11th gen mobile (Tiger Lake)";

        double bclk = Bclk(r64);
        ulong sa = r64(0x5918);
        uint bios = r32(0x5E04);
        double mclk = ((sa >> 2) & 0xFF) * bclk;
        mclk *= 1 << (int)((bios >> 12) & 3);
        if ((bios & 0xF00) == 0) mclk *= 133.34 / 100.0;
        r.DataRate = mclk * 2;

        for (int mc = 0; mc < 2; mc++)
        {
            int b = mc * 0x10000;
            uint size = r32(b + 0xD80C);
            if (size == 0xFFFFFFFF || ((size >> 16) & 0x7F) + (size & 0x7F) == 0) continue;

            var c = new ImcChannel { Name = mc == 0 ? "Controller 0" : "Controller 1" };
            ulong pre = r64(b + 0xE000);
            uint odt = r32(b + 0xE070);
            c.Ticks["tCL"] = Bits(odt, 16, 7);

            if (!adl)
            {
                int tRP = Bits(pre, 0, 7), tRAS = Bits(pre, 33, 8);
                c.Ticks["tRCD"] = Bits(pre, 41, 7);
                c.Ticks["tRP"] = tRP;
                c.Ticks["tRAS"] = tRAS;
                c.Ticks["tRC"] = tRAS + tRP;
                r.Channels.Add(c);
                continue;
            }

            bool ddr5 = (r32(b + 0xD800) & 7) is 1 or 2;
            if (ddr5) r.MemoryType = "DDR5";
            int halfBl = ddr5 ? 8 : 4;

            uint act = r32(b + 0xE008);
            uint rdrd = r32(b + 0xE00C);
            uint wrrd = r32(b + 0xE014);
            uint rftp = r32(b + 0xE43C);
            uint gs = r32(b + 0xE088);

            int tRPa = Bits(pre, 0, 8), tRASa = Bits(pre, 42, 9);
            int tCWL = Bits(odt, 24, 8), tWRPRE = Bits(pre, 32, 10);
            int wrrdSg = Bits(wrrd, 0, 9), wrrdDg = Bits(wrrd, 9, 9);

            c.Ticks["tRCD"] = Bits(pre, 51, 8);
            c.Ticks["tRP"] = tRPa;
            c.Ticks["tRAS"] = tRASa;
            c.Ticks["tRC"] = tRASa + tRPa;
            c.Ticks["tRFC1"] = Bits(rftp, 18, 13);
            c.Ticks["tREFI"] = Bits(rftp, 0, 18);
            c.Ticks["tRRDS"] = Bits(act, 15, 7);
            c.Ticks["tRRDL"] = Bits(act, 9, 6);
            c.Ticks["tFAW"] = Bits(act, 0, 9);
            c.Ticks["tCCDL"] = Bits(rdrd, 0, 7);
            c.Ticks["tCWL"] = tCWL;
            c.Ticks["tRTP"] = Bits(pre, 13, 7);
            c.Ticks["tWRPRE"] = tWRPRE;
            c.Ticks["tWRRD_sg"] = wrrdSg;
            c.Ticks["tWRRD_dg"] = wrrdDg;
            if (tWRPRE - tCWL - halfBl > 0) c.Ticks["tWR"] = tWRPRE - tCWL - halfBl;
            if (wrrdDg - tCWL - halfBl > 0) c.Ticks["tWTRS"] = wrrdDg - tCWL - halfBl;
            if (wrrdSg - tCWL - halfBl > 0) c.Ticks["tWTRL"] = wrrdSg - tCWL - halfBl;

            string gear = (gs & 0x8000) != 0 ? "Gear 4" : (gs & 0x80000000) != 0 ? "Gear 2" : "Gear 1";
            r.CommandRate = $"{CmdRate(Bits(gs, 3, 2))}, {gear}";
            r.Channels.Add(c);
        }

        if (adl)
            r.Notes.Add("tWR, tWTR_S and tWTR_L are derived (tWRPRE / tWRRD − tCWL − BL/2); raw register values are listed too.");
        else
            r.Notes.Add("Only primary timings (tCL, tRCD, tRP, tRAS) are read on this generation.");
    }

    private static double Bclk(Func<int, ulong> r64)
    {
        double khz = r64(0x5F60) & 0xFFFFFFFF;
        return khz > 50_000 && khz < 200_000 ? khz / 1000.0 : 100.0;
    }

    private static string CmdRate(int v) => v switch { 0 => "1N", 1 => "2N", 2 => "3N", _ => "N:1" };

    // ---------------------------------------------------------------------------------------
    // AMD Ryzen (UMC via SMN)
    // ---------------------------------------------------------------------------------------
    private static ImcResult ReadAmd(int family, int model)
    {
        // AM5 (Zen 4 / Zen 5) = DDR5: same UMC timing registers, memory clock stored directly in MHz.
        bool ddr5 = family == 0x1A || (family == 0x19 && (model >= 0x60 || (model >= 0x10 && model <= 0x1F)));
        if (family < 0x17 || family > 0x1A)
            throw new PawnIoException($"This AMD CPU (family 0x{family:X}) is not supported – Ryzen (Zen) is required.");

        using var io = PawnIo.Open("AMDFamily17");
        using var mutex = new Mutex(false, @"Global\Access_PCI");
        bool locked = false;
        try
        {
            try { locked = mutex.WaitOne(2000); } catch (AbandonedMutexException) { locked = true; }
            uint Smn(uint a) => (uint)io.Execute("ioctl_read_smn", a);

            var r = new ImcResult
            {
                Controller = ddr5 ? "AMD Ryzen AM5 (Zen 4 / Zen 5, DDR5)" : "AMD Ryzen AM4 (Zen 1–3, DDR4)",
                MemoryType = ddr5 ? "DDR5" : "DDR4",
            };
            for (int ch = 0; ch < 2; ch++)
            {
                uint o = (uint)ch * 0x100000;
                uint cfg = Smn(o + 0x50200);
                if (cfg == 0x300 || cfg == 0 || cfg == 0xFFFFFFFF) continue;

                if (r.DataRate == 0)
                {
                    r.DataRate = ddr5 ? (cfg & 0xFFFF) * 2.0 : (cfg & 0x7F) / 3.0 * 100.0 * 2;
                    r.CommandRate = ((cfg >> 10) & 1) != 0 ? "2T" : "1T";
                    r.CommandRate += ((cfg >> 11) & 1) != 0 ? ", GDM on" : ", GDM off";
                }

                uint v204 = Smn(o + 0x50204), v208 = Smn(o + 0x50208), v20C = Smn(o + 0x5020C);
                uint v210 = Smn(o + 0x50210), v214 = Smn(o + 0x50214), v218 = Smn(o + 0x50218);
                uint v260 = Smn(o + 0x50260), v264 = Smn(o + 0x50264);
                if (v260 != v264 && v260 == 0x21060138) v260 = v264;

                var c = new ImcChannel { Name = ch == 0 ? "Channel A" : "Channel B" };
                c.Ticks["tCL"] = Bits(v204, 0, 6);
                c.Ticks["tRAS"] = Bits(v204, 8, 7);
                c.Ticks["tRCD"] = Bits(v204, 16, 6);
                c.Ticks["tRCDWR"] = Bits(v204, 24, 6);
                c.Ticks["tRC"] = Bits(v208, 0, 8);
                c.Ticks["tRP"] = Bits(v208, 16, 6);
                c.Ticks["tRRDS"] = Bits(v20C, 0, 5);
                c.Ticks["tRRDL"] = Bits(v20C, 8, 5);
                c.Ticks["tRTP"] = Bits(v20C, 24, 5);
                c.Ticks["tFAW"] = Bits(v210, 0, 8);
                c.Ticks["tCWL"] = Bits(v214, 0, 6);
                c.Ticks["tWTRS"] = Bits(v214, 8, 5);
                c.Ticks["tWTRL"] = Bits(v214, 16, 7);
                c.Ticks["tWR"] = Bits(v218, 0, 8);
                if (ddr5)
                {
                    c.Ticks["tRFC1"] = Bits(v260, 0, 11);
                    // DDR5 write-to-read: tCCD_L_WTR / tCCD_S_WTR = tCWL + BL/2 + tWTR_L / tWTR_S
                    c.Ticks["tWRRD_sg"] = c.Ticks["tCWL"] + 8 + c.Ticks["tWTRL"];
                    c.Ticks["tWRRD_dg"] = c.Ticks["tCWL"] + 8 + c.Ticks["tWTRS"];
                }
                else
                {
                    c.Ticks["tRFC1"] = Bits(v260, 0, 10);
                    c.Ticks["tRFC2"] = Bits(v260, 11, 10);
                    c.Ticks["tRFC4"] = Bits(v260, 22, 10);
                }
                r.Channels.Add(c);
            }
            if (r.Channels.Count == 0) throw new PawnIoException("No populated memory channel was found.");
            r.Notes.Add("tCCD_L is not exposed by the Ryzen memory controller, so it is not read.");
            if (ddr5) r.Notes.Add("DDR5: tRFC2 / tRFCsb are not read; tCCD_L_WTR / tCCD_S_WTR are derived (tCWL + 8 + tWTR).");
            return r;
        }
        finally
        {
            if (locked) mutex.ReleaseMutex();
        }
    }
}
