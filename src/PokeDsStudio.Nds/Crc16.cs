namespace PokeDsStudio.Nds;

/// <summary>CRC-16 (reflected polynomial 0xA001, init 0xFFFF) used by the NDS header.</summary>
public static class Crc16
{
    private static readonly ushort[] s_table = BuildTable();

    private static ushort[] BuildTable()
    {
        ushort[] table = new ushort[256];
        for (int i = 0; i < 256; i++)
        {
            int crc = i;
            for (int b = 0; b < 8; b++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
            }

            table[i] = (ushort)crc;
        }

        return table;
    }

    /// <summary>Returns the CRC-16 of the data, starting from an initial value of 0xFFFF by default.</summary>
    public static ushort Compute(ReadOnlySpan<byte> data, ushort initial = 0xFFFF)
    {
        int crc = initial;
        foreach (byte b in data)
        {
            crc = (crc >> 8) ^ s_table[(crc ^ b) & 0xFF];
        }

        return (ushort)crc;
    }
}
