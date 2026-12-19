using System.Runtime.Intrinsics.X86;
using System.Text;

namespace KubuniusXmpEditor;

/// <summary>SPD read from one installed memory module.</summary>
public sealed class DimmSpd
{
    public required int Address { get; init; }
    public required bool Ddr5 { get; init; }
    public required byte[] Data { get; init; }
    /// <summary>True when only part of the SPD could be read (DDR5 page switching blocked).</summary>
    public bool Partial { get; init; }

    public string Slot => $"SMBus 0x{Address:X2} (slot {Address - 0x50 + 1})";

    public string Summary
    {
        get
        {
            string type = Ddr5 ? "DDR5" : Data[2] switch { 0x0C => "DDR4", 0x0E => "DDR4E", _ => $"type 0x{Data[2]:X2}" };
            string part = Ddr5 ? KubuniusXmpEditor.Ddr5.GetPart(Data) : Spd.GetPart(Data);
            if (string.IsNullOrWhiteSpace(part)) part = "(no part number)";
            string vendor = Ddr5 ? Spd.Vendor(Data[512], Data[513]) : Spd.Vendor(Data[320], Data[321]);
            return $"{Slot}: {type}  {part}  –  {vendor}{(Partial ? "  [partial]" : "")}";
        }
    }
}

/// <summary>
/// Reads the SPD EEPROMs of the installed DIMMs over SMBus through PawnIO
/// (SmbusI801 on Intel chipsets, SmbusPIIX4 on AMD). Read-only, except for the page-select
/// commands the SPD chips require (DDR4 EE1004 SPA0/SPA1, DDR5 SPD5118 MR11).
/// </summary>
public static class SpdReader
{
    private const ulong Write = 0, Read = 1;
    private const ulong ProtoByte = 1, ProtoByteData = 2;

    public static string? RequiredModule()
    {
        if (!X86Base.IsSupported) return null;
        var l0 = X86Base.CpuId(0, 0);
        var vb = new byte[12];
        BitConverter.GetBytes(l0.Ebx).CopyTo(vb, 0);
        BitConverter.GetBytes(l0.Edx).CopyTo(vb, 4);
        BitConverter.GetBytes(l0.Ecx).CopyTo(vb, 8);
        return Encoding.ASCII.GetString(vb) switch
        {
            "GenuineIntel" => "SmbusI801",
            "AuthenticAMD" => "SmbusPIIX4",
            _ => null,
        };
    }

    public static List<DimmSpd> ReadAll(IProgress<string>? progress = null)
    {
        string module = RequiredModule() ?? throw new PawnIoException("Unsupported CPU vendor – Intel or AMD is required.");
        using var io = PawnIo.Open(module);
        using var mutex = new Mutex(false, @"Global\Access_SMBUS.HTP.Method");
        bool locked = false;
        try
        {
            try { locked = mutex.WaitOne(3000); } catch (AbandonedMutexException) { locked = true; }

            int? ReadByte(int addr, int reg)
            {
                try { return (int)(io.ExecuteMulti("ioctl_smbus_xfer", 1, (ulong)addr, Read, (ulong)reg, ProtoByteData, 0)[0] & 0xFF); }
                catch (PawnIoException ex) when (!ex.AccessDenied) { return null; }
            }
            bool WriteByteData(int addr, int reg, int value)
            {
                try { io.ExecuteMulti("ioctl_smbus_xfer", 1, (ulong)addr, Write, (ulong)reg, ProtoByteData, (ulong)value); return true; }
                catch (PawnIoException ex) when (!ex.AccessDenied) { return false; }
            }
            void SelectDdr4Page(int page)
            {
                // EE1004: a write to SPA0 (0x36) / SPA1 (0x37) selects page 0 / 1 for all DIMMs
                try { io.ExecuteMulti("ioctl_smbus_xfer", 1, page == 0 ? 0x36UL : 0x37UL, Write, 0, ProtoByte, 0); }
                catch (PawnIoException ex) when (!ex.AccessDenied) { /* no DDR4 on the bus */ }
            }

            var found = new List<DimmSpd>();
            SelectDdr4Page(0);

            for (int addr = 0x50; addr <= 0x57; addr++)
            {
                progress?.Report($"Probing SMBus address 0x{addr:X2}…");
                int? b0 = ReadByte(addr, 0);
                if (b0 is null) continue;
                int? b1 = ReadByte(addr, 1);

                if (b0 == 0x51 && b1 == 0x18)
                {
                    // ---- DDR5: SPD5118 hub, NVM visible at 0x80-0xFF in 128-byte pages chosen by MR11
                    var data = new byte[Ddr5.Size];
                    bool partial = false;
                    for (int page = 0; page < 8; page++)
                    {
                        progress?.Report($"Reading DDR5 SPD at 0x{addr:X2} – page {page + 1}/8…");
                        if (!WriteByteData(addr, 0x0B, page))
                        {
                            if (page == 0) { ReadBlock(addr, data, 0); }
                            partial = true;
                            break;
                        }
                        if (!ReadBlock(addr, data, page * 128)) { partial = true; break; }
                    }
                    WriteByteData(addr, 0x0B, 0);
                    found.Add(new DimmSpd { Address = addr, Ddr5 = true, Data = data, Partial = partial });
                }
                else
                {
                    // ---- DDR4: EE1004, 2 pages × 256 bytes
                    var data = new byte[Spd.Size];
                    bool ok = true;
                    for (int page = 0; page < 2 && ok; page++)
                    {
                        progress?.Report($"Reading DDR4 SPD at 0x{addr:X2} – page {page + 1}/2…");
                        SelectDdr4Page(page);
                        for (int i = 0; i < 256; i++)
                        {
                            int? v = ReadByte(addr, i);
                            if (v is null) { ok = false; break; }
                            data[page * 256 + i] = (byte)v.Value;
                        }
                    }
                    SelectDdr4Page(0);
                    found.Add(new DimmSpd { Address = addr, Ddr5 = false, Data = data, Partial = !ok });
                }
            }

            bool ReadBlock(int addr, byte[] data, int offset)
            {
                for (int i = 0; i < 128; i++)
                {
                    int? v = ReadByte(addr, 0x80 + i);
                    if (v is null) return false;
                    data[offset + i] = (byte)v.Value;
                }
                return true;
            }

            if (found.Count == 0)
                throw new PawnIoException("No memory module answered on the SMBus (addresses 0x50–0x57).\n" +
                                          "On some boards the SPD is on a secondary SMBus port that cannot be reached.");
            return found;
        }
        finally
        {
            if (locked) mutex.ReleaseMutex();
        }
    }
}
