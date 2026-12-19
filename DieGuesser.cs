using System.Text.RegularExpressions;

namespace KubuniusXmpEditor;

/// <summary>
/// Best-effort DRAM die identification (B-die, CJR, M-die…), similar to what Thaiphoon / TestMem tools show.
/// Order of evidence: module part number of the DRAM maker → DRAM stepping byte → density + XMP heuristics.
/// </summary>
public static class DieGuesser
{
    private const int Samsung = 0x00CE, Hynix = 0x00AD, Micron = 0x002C, Nanya = 0x030B;

    public static string Guess(byte[] d)
    {
        bool ddr5 = Ddr5.IsDdr5(d);
        int vendor = ddr5 ? Key(d[552], d[553]) : Key(d[350], d[351]);
        int densGb = ddr5 ? Ddr5DensityGb(d) : Ddr4DensityGb(d);
        string part = (ddr5 ? Ddr5.GetPart(d) : Spd.GetPart(d)).Trim().ToUpperInvariant();
        string maker = vendor switch
        {
            Samsung => "Samsung", Hynix => "SK Hynix", Micron => "Micron", Nanya => "Nanya",
            0 => "Unknown", _ => "Other vendor",
        };
        string dens = densGb > 0 ? $" {densGb}Gb" : "";

        // 1) part number of a module made by the DRAM maker itself
        string? fromPart = FromPartNumber(part, ddr5);
        if (fromPart is not null) return $"{maker}{dens} {fromPart}";

        // 2) DRAM stepping byte holding an ASCII letter (set by some vendors)
        byte step = ddr5 ? d[554] : d[349];
        if (step >= 'A' && step <= 'Z' && vendor != 0)
            return $"{maker}{dens} {(char)step}-die";

        // 3) heuristics
        string? h = ddr5 ? Ddr5Heuristic(d, vendor, densGb) : Ddr4Heuristic(d, vendor, densGb);
        if (h is not null) return $"{maker}{dens} {h}";
        return vendor == 0 ? "Unknown (no DRAM vendor in SPD)" : $"{maker}{dens} – die revision not identifiable";
    }

    // ---- part numbers --------------------------------------------------------------------
    private static string? FromPartNumber(string pn, bool ddr5)
    {
        Match m;
        if (!ddr5)
        {
            // Samsung DDR4: M378A1K43BB2 → 10th character = die revision (B-die)
            if (Regex.IsMatch(pn, @"^M(378|471|393|391|474)A") && pn.Length > 9 && char.IsLetter(pn[9]))
                return $"{pn[9]}-die";

            // SK Hynix DDR4: HMA81GU6CJR8N → CJR = C-die
            m = Regex.Match(pn, @"^HMA\w*?(?:U6|S6|U7|S8|R7|R8|L7|L8|G7|G8|U8|S7)([A-Z])([A-Z])R");
            if (m.Success) return $"{m.Groups[1].Value}-die ({m.Groups[1].Value}{m.Groups[2].Value}R)";

            // Micron DDR4 modules: MTA8ATF1G64AZ-2G6E1 → E-die
            m = Regex.Match(pn, @"^MTA\w+-\dG\d([A-Z])\d?$");
            if (m.Success) return $"Rev. {m.Groups[1].Value} ({m.Groups[1].Value}-die)";

            // Crucial / Ballistix: BL8G32C16U4B.M8FE1, CT16G4DFRA32A.C16FE → E-die
            m = Regex.Match(pn, @"\.[A-Z0-9]{1,3}F([A-Z])\d?$");
            if ((pn.StartsWith("CT") || pn.StartsWith("BL")) && m.Success)
                return $"Rev. {m.Groups[1].Value} ({m.Groups[1].Value}-die)";
        }
        else
        {
            // SK Hynix DDR5: HMCG78AGBUA081N → A-die, HMCG78MEBUA081N → M-die
            m = Regex.Match(pn, @"^HMC\w{3}([A-Z])[A-Z]{2}[UR]");
            if (m.Success) return $"{m.Groups[1].Value}-die";

        }
        return null;
    }

    // ---- heuristics (third-party modules: G.Skill, Corsair, Kingston…) -----------------------
    private static string? Ddr4Heuristic(byte[] d, int vendor, int densGb)
    {
        var (rate, cl) = Ddr4BestXmp(d);
        switch (vendor)
        {
            case Samsung when densGb == 8:
                // only B-die reaches ≥3200 at CL14 or ≥3600 at CL15/16 at stock XMP
                if (rate >= 3200 && cl > 0 && (rate / (double)cl) >= 228) return "B-die (likely – XMP " + rate + " CL" + cl + ")";
                return "– B/C/D-die (XMP does not point to B-die)";
            case Samsung when densGb == 16: return "– M-die or A-die (16Gb)";
            case Samsung when densGb == 4: return "– E-die / D-die (4Gb)";
            case Hynix when densGb == 8:
                if (rate >= 4000) return "– DJR or CJR (likely, high XMP)";
                return "– CJR / DJR / MFR / AFR";
            case Hynix when densGb == 16: return "– CJR or MJR (16Gb)";
            case Micron when densGb == 8:
                if (rate >= 3600) return "– Rev. E (likely, high XMP)";
                return "– Rev. B / E / H";
            case Micron when densGb == 16: return "– Rev. B / E / F / J (16Gb)";
            case Nanya: return "– Nanya die";
        }
        return null;
    }

    private static string? Ddr5Heuristic(byte[] d, int vendor, int densGb)
    {
        int rate = Ddr5BestRate(d);
        switch (vendor)
        {
            case Hynix when densGb == 16:
                return rate >= 6800 ? "A-die (likely – profile " + rate + " MT/s)" : "– M-die or A-die (16Gb)";
            case Hynix when densGb == 24: return "M-die (24Gb, likely)";
            case Hynix when densGb == 32: return "A-die (32Gb, likely)";
            case Samsung when densGb == 16: return "– M-die or B-die (16Gb)";
            case Samsung when densGb == 24: return "– 24Gb die";
            case Micron when densGb == 16: return "– Rev. B / D (16Gb)";
            case Micron when densGb == 24: return "– 24Gb die";
        }
        return null;
    }

    // ---- helpers --------------------------------------------------------------------------
    private static int Key(byte cont, byte code) => ((cont & 0x7F) << 8) | code;

    private static int Ddr4DensityGb(byte[] d)
    {
        int[] mb = { 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 12288, 24576 };
        int i = d[4] & 0x0F;
        return i < mb.Length && mb[i] >= 1024 ? mb[i] / 1024 : 0;
    }

    private static int Ddr5DensityGb(byte[] d)
    {
        int[] gb = { 0, 4, 8, 12, 16, 24, 32, 48, 64 };
        int i = d[4] & 0x1F;
        return i < gb.Length ? gb[i] : 0;
    }

    /// <summary>Fastest enabled XMP 2.0 profile: data rate and CL.</summary>
    private static (int rate, int cl) Ddr4BestXmp(byte[] d)
    {
        int bestRate = 0, bestCl = 0;
        for (int p = 1; p <= 2; p++)
        {
            if (!Spd.XmpEnabled(d, p)) continue;
            var l = ProfileLayout.Xmp(p);
            int tck = Spd.TimePs(d, l.Tck, l.TckFine);
            if (tck <= 0) continue;
            int rate = (int)Math.Round(2_000_000.0 / tck);
            var cl = l.Timings.First(t => t.Name == "tCL");
            int ps = Spd.TimePs(d, cl.Mtb, cl.Fine);
            int ticks = (ps + tck - 1) / tck;
            if (rate > bestRate) { bestRate = rate; bestCl = ticks; }
        }
        return (bestRate, bestCl);
    }

    private static int Ddr5BestRate(byte[] d)
    {
        int best = 0;
        foreach (var p in new[] { Profile5.Xmp(1), Profile5.Xmp(2), Profile5.Expo(1), Profile5.Expo(2) })
        {
            if (!Ddr5.ProfileEnabled(d, p)) continue;
            int tck = Ddr5.Word(d, p.TckOff);
            if (tck > 0) best = Math.Max(best, (int)Math.Round(2_000_000.0 / tck));
        }
        return best;
    }
}
