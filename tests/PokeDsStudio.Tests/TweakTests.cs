using System.Buffers.Binary;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Tweaks;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Game tweaks (instant text, reusable TMs, National Pokédex), on the real ROMs.</summary>
public class TweakTests
{
    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        string? path = dir is null ? null : Path.Combine(dir, name + ".nds");
        return TestRoms.Accept(path);
    }

    private static RomProject Reload(RomProject p)
    {
        p.Flush();
        return RomProject.FromRom(p.SourcePath, RomTestTools.Reload(p.Rom));
    }

    /// <summary>Copy of the decompressed ARM9 (DP is not compressed: without a copy, the modified array would be
    /// read).</summary>
    private static byte[] Arm9(RomProject p)
    {
        return (byte[])EncounterLocations.DecompressedArm9Copy(p.Rom).Clone();
    }

    /// <summary>Bytes that differ between two decompressed ARM9s (excluding "compressedStaticEnd", zeroed on
    /// decompression).</summary>
    private static List<int> Diff(RomProject p, byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        int compEnd = p.Rom.FindModuleParamsOffset() + 0x14;
        return Enumerable.Range(0, a.Length).Where(i => (i < compEnd || i >= compEnd + 4) && a[i] != b[i]).ToList();
    }

    public static TheoryData<string, bool> AllRoms
    {
        get
        {
            return new()
            {
                { "diamond", true }, { "pearl", true }, { "heartgold", true }, { "soulsilver", true },
                { "black", false }, { "white", false }, { "black2", false },
            };
        }
    }

    public static TheoryData<string> Gen5Roms
    {
        get
        {
            return new() { "black", "white", "black2" };
        }
    }

    // ------------------------------------------------------------------ Instant text

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void InstantText_FoundOnGen4_AndRoundTrips(string name, bool isGen4)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(InstantText.IsSupported(p)); // Gen 4 and Gen 5
        Assert.False(InstantText.IsEnabled(p));
        if (!isGen4)
        {
            return; // see InstantText_Gen5_RoundTrips
        }

        byte[] original = Arm9(p);
        // The Gen 5 patterns find nothing in Gen 4.
        Assert.Null(InstantText.FindGen5(original));
        InstantText.Gen4Sites sites = InstantText.FindGen4(original)!;
        Assert.False(sites.IsDelayPatched || sites.IsPrinterPatched);
        // The original code is exactly what we know how to re-emit.
        Assert.Equal(InstantText.EmitOriginal(sites.Printer, sites.Params), original.AsSpan(sites.Printer, InstantText.PrinterSize).ToArray());

        InstantText.SetEnabled(p, true);
        InstantText.SetEnabled(p, true); // idempotent
        RomProject reloaded = Reload(p);
        Assert.True(InstantText.IsEnabled(reloaded));
        byte[] patched = Arm9(reloaded);
        // Only the two delays and the print task change (the literal that follows is preserved).
        Assert.All(Diff(p, original, patched), i => Assert.True(
            i == sites.Delay + 10 || i == sites.Delay + 18 || (i >= sites.Printer && i < sites.Printer + InstantText.PrinterSize), $"byte 0x{i:X} changed"));
        Assert.Equal(1, patched[sites.Delay + 10]);
        Assert.Equal(1, patched[sites.Delay + 18]);
        Assert.Equal(original.AsSpan(sites.Printer + InstantText.PrinterSize, 4).ToArray(), patched.AsSpan(sites.Printer + InstantText.PrinterSize, 4).ToArray());

        InstantText.SetEnabled(reloaded, false);
        Assert.Empty(Diff(p, original, Arm9(reloaded)));
        Assert.False(InstantText.IsEnabled(Reload(reloaded)));
    }

    [Theory]
    [MemberData(nameof(Gen5Roms))]
    public void InstantText_Gen5_RoundTrips(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(InstantText.IsSupported(p));
        Assert.False(InstantText.IsEnabled(p));
        byte[] original = Arm9(p);
        InstantText.Gen5Site site = InstantText.FindGen5(original)!;
        Assert.False(site.IsPatched);
        // "Wait for text" function: cmp r0,#5 ; bcc ; movs r0,#4 ; ldr r1,=table ; ldrsb r0,[r1,r0] ; pop {r3,pc}.
        // The table it points to is the original speeds (slow 3, medium 1, fast -2: 2 characters per frame…).
        int literal = ((site.Offset + 6 + 4) & ~3) + original[site.Offset + 6] * 4;
        int table = (int)(BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(literal)) - p.Rom.Header.Arm9RamAddress);
        Assert.Equal(new sbyte[] { 3, 1, -2 }, original.AsSpan(table, 3).ToArray().Select(b => (sbyte)b));
        // A negative value = number of characters per frame; -127 still fits in a signed byte (some callers store it
        // that way).
        Assert.Equal(-127, InstantText.Gen5Wait);

        InstantText.SetEnabled(p, true);
        InstantText.SetEnabled(p, true); // idempotent
        RomProject reloaded = Reload(p);
        Assert.True(InstantText.IsEnabled(reloaded));
        Assert.True(InstantText.IsSupported(reloaded));
        byte[] patched = Arm9(reloaded);
        // movs r0,#127 ; negs r0,r0 ; nop ; (ldr r1 preserved) ; nop ; pop {r3,pc}.
        Assert.All(Diff(p, original, patched), i => Assert.True(
            (i >= site.Offset && i < site.Offset + 6) || i == site.Offset + 8 || i == site.Offset + 9, $"byte 0x{i:X} changed"));
        Assert.Equal(new byte[] { 0x7F, 0x20, 0x40, 0x42, 0xC0, 0x46 }, patched.AsSpan(site.Offset, 6).ToArray());
        Assert.Equal(new byte[] { 0xC0, 0x46, 0x08, 0xBD }, patched.AsSpan(site.Offset + 8, 4).ToArray());
        Assert.Equal(new InstantText.Gen5Site(site.Offset, true), InstantText.FindGen5(patched));

        InstantText.SetEnabled(reloaded, false);
        Assert.Empty(Diff(p, original, Arm9(reloaded)));
        Assert.False(InstantText.IsEnabled(Reload(reloaded)));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    public void InstantText_PrinterTaskBehaves(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] arm9 = Arm9(p);
        InstantText.Gen4Sites s = InstantText.FindGen4(arm9)!;

        // Original code: a single render per call; "printed" → copy + callback.
        byte[] orig = (byte[])arm9.Clone();
        Assert.Equal(["render", "copy", "callback"], PrinterRun(orig, s, [0]).Calls);
        Assert.Equal(["render", "callback"], PrinterRun(orig, s, [3]).Calls);
        Assert.Equal(["render", "destroy"], PrinterRun(orig, s, [1]).Calls);

        // Tweaked: chains the characters, a single copy, then callback / destroy.
        byte[] patched = (byte[])arm9.Clone();
        InstantText.EmitPatched(s.Printer, s.Params).CopyTo(patched, s.Printer);
        Assert.Equal(["render", "render", "render", "render", "copy", "callback"], PrinterRun(patched, s, [0, 0, 0, 3]).Calls);
        Assert.Equal(["render", "render", "copy", "destroy"], PrinterRun(patched, s, [0, 1]).Calls);
        Assert.Equal(["render", "callback"], PrinterRun(patched, s, [3]).Calls);   // waiting: no copy
        Assert.Equal(["render", "destroy"], PrinterRun(patched, s, [1]).Calls);    // end with no characters: no copy
        Assert.Equal(["render", "render", "copy"], PrinterRun(patched, s, [0, 3], hasCallback: false).Calls); // no callback defined
        Assert.Empty(PrinterRun(patched, s, [0], isPaused: true).Calls);
        PrinterResult cbOnly = PrinterRun(patched, s, [0], callbackResult: 1);
        Assert.Equal(["callback"], cbOnly.Calls);
        Assert.Equal(7, cbOnly.CallbackResult); // the callback's result is stored in the structure
        // Identifier passed to destroy, window passed to copy, colors read from the structure.
        PrinterResult finish = PrinterRun(patched, s, [0, 1]);
        Assert.Equal(0x55, finish.DestroyedId);
        Assert.Equal(0x0DDBA11u, finish.CopiedWindow);
        Assert.Equal((0x11, 0x22, 0x33), finish.Colors);
    }

    private sealed record PrinterResult(List<string> Calls, int CallbackResult, int DestroyedId, uint CopiedWindow, (int, int, int) Colors);

    /// <summary>Runs the print task in a mini Thumb emulator, the render returning the given results.</summary>
    private static PrinterResult PrinterRun(byte[] arm9, InstantText.Gen4Sites s, int[] renders,
        bool isPaused = false, int callbackResult = 0, bool hasCallback = true)
    {
        const uint Printer = 0x30000000;
        const uint CallbackAddr = 0x40000001;
        InstantText.PrinterParams prm = s.Params;
        var cpu = new MiniThumb(arm9);
        uint pauseAddr = BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(s.Printer + InstantText.PrinterSize));
        cpu.Write8(pauseAddr, isPaused ? (byte)1 : (byte)0);
        cpu.Write32(Printer + 4, 0x0DDBA11);
        cpu.Write8(Printer + (uint)prm.CallbackResult, (byte)callbackResult);
        cpu.Write32(Printer + (uint)prm.Callback, hasCallback ? CallbackAddr : 0);
        cpu.Write8(Printer + (uint)prm.Id, 0x55);
        cpu.Write8(Printer + (uint)prm.Fg, 0x11);
        cpu.Write8(Printer + (uint)prm.Bg, 0x22);
        cpu.Write8(Printer + (uint)prm.Shadow, 0x33);

        var calls = new List<string>();
        int next = 0;
        int destroyed = -1;
        uint window = 0;
        (int, int, int) colors = default;
        cpu.Stubs[(uint)prm.GenerateColors] = c => colors = ((int)c.R[0], (int)c.R[1], (int)c.R[2]);
        cpu.Stubs[(uint)prm.Render] = c =>
        {
            Assert.Equal(Printer, c.R[0]);
            calls.Add("render");
            c.R[0] = (uint)renders[next++];
        };
        cpu.Stubs[(uint)prm.CopyToVram] = c =>
        {
            calls.Add("copy");
            window = c.R[0];
        };
        cpu.Stubs[(uint)prm.Destroy] = c =>
        {
            calls.Add("destroy");
            destroyed = (int)c.R[0];
        };
        cpu.Stubs[CallbackAddr & ~1u] = c =>
        {
            calls.Add("callback");
            Assert.Equal(Printer, c.R[0]);
            c.R[0] = 7;
        };
        cpu.Call((uint)s.Printer, r0: 0, r1: Printer);
        if (calls.Contains("render"))
        {
            Assert.Equal(renders.Length, next); // all the expected results were consumed
        }

        return new PrinterResult(calls, cpu.Read8(Printer + (uint)prm.CallbackResult), destroyed, window, colors);
    }

    /// <summary>Minimal Thumb interpreter (just the instructions of the print task).</summary>
    private sealed class MiniThumb(byte[] code)
    {
        public readonly uint[] R = new uint[16];
        public readonly Dictionary<uint, Action<MiniThumb>> Stubs = [];
        private readonly Dictionary<uint, byte> _mem = [];
        private bool _isZeroSet;
        private bool _isCarrySet;
        private const uint ReturnAddr = 0x7FFFFFF0;
        private const uint StackTop = 0x20000000;

        public byte Read8(uint a)
        {
            return a < code.Length ? code[a] : _mem.GetValueOrDefault(a);
        }

        public void Write8(uint a, byte v)
        {
            _mem[a] = v;
        }

        public uint Read32(uint a)
        {
            return (uint)(Read8(a) | Read8(a + 1) << 8 | Read8(a + 2) << 16 | Read8(a + 3) << 24);
        }

        public void Write32(uint a, uint v)
        {
            for (int i = 0; i < 4; i++)
            {
                Write8(a + (uint)i, (byte)(v >> (8 * i)));
            }
        }

        private int Op(uint a)
        {
            return code[a] | code[a + 1] << 8;
        }

        public void Call(uint entry, uint r0, uint r1)
        {
            R[0] = r0;
            R[1] = r1;
            R[13] = StackTop;
            R[14] = ReturnAddr;
            uint pc = entry;
            for (int steps = 0; pc != ReturnAddr; steps++)
            {
                Assert.True(steps < 10_000, "endless loop");
                int op = Op(pc);
                uint next = pc + 2;
                if ((op & 0xFE00) == 0xB400) // push {..., lr?}
                {
                    var regs = Enumerable.Range(0, 8).Where(i => (op >> i & 1) != 0).Select(i => (uint)i).ToList();
                    if ((op & 0x100) != 0)
                    {
                        regs.Add(14);
                    }

                    R[13] -= (uint)(4 * regs.Count);
                    for (int i = 0; i < regs.Count; i++)
                    {
                        Write32(R[13] + (uint)(4 * i), R[regs[i]]);
                    }
                }
                else if ((op & 0xFE00) == 0xBC00) // pop {..., pc?}
                {
                    var regs = Enumerable.Range(0, 8).Where(i => (op >> i & 1) != 0).Select(i => (uint)i).ToList();
                    if ((op & 0x100) != 0)
                    {
                        regs.Add(15);
                    }

                    for (int i = 0; i < regs.Count; i++)
                    {
                        uint v = Read32(R[13] + (uint)(4 * i));
                        if (regs[i] == 15)
                        {
                            next = v & ~1u;
                        }
                        else
                        {
                            R[regs[i]] = v;
                        }
                    }

                    R[13] += (uint)(4 * regs.Count);
                }
                else if ((op & 0xF800) == 0x4800)
                {
                    R[op >> 8 & 7] = Read32(((pc + 4) & ~3u) + (uint)(op & 0xFF) * 4);
                }
                else if ((op & 0xFE00) == 0x1C00)
                {
                    R[op & 7] = R[op >> 3 & 7] + (uint)(op >> 6 & 7); // adds rd,rn,#imm3
                }
                else if ((op & 0xF800) == 0x3000)
                {
                    R[op >> 8 & 7] += (uint)(op & 0xFF);             // adds rd,#imm8
                }
                else if ((op & 0xF800) == 0x2000)
                {
                    R[op >> 8 & 7] = (uint)(op & 0xFF);              // movs
                }
                else if ((op & 0xF800) == 0x2800)
                {
                    uint a = R[op >> 8 & 7];
                    uint b = (uint)(op & 0xFF);
                    _isZeroSet = a == b;
                    _isCarrySet = a >= b;
                }
                else if ((op & 0xF800) == 0x7800)
                {
                    R[op & 7] = Read8(R[op >> 3 & 7] + (uint)(op >> 6 & 31));
                }
                else if ((op & 0xF800) == 0x7000)
                {
                    Write8(R[op >> 3 & 7] + (uint)(op >> 6 & 31), (byte)R[op & 7]);
                }
                else if ((op & 0xF800) == 0x8800)
                {
                    uint a = R[op >> 3 & 7] + (uint)(op >> 6 & 31) * 2;
                    R[op & 7] = (uint)(Read8(a) | Read8(a + 1) << 8);
                }
                else if ((op & 0xF800) == 0x8000)
                {
                    uint a = R[op >> 3 & 7] + (uint)(op >> 6 & 31) * 2;
                    Write8(a, (byte)R[op & 7]);
                    Write8(a + 1, (byte)(R[op & 7] >> 8));
                }
                else if ((op & 0xF800) == 0x6800)
                {
                    R[op & 7] = Read32(R[op >> 3 & 7] + (uint)(op >> 6 & 31) * 4);
                }
                else if ((op & 0xF000) == 0xD000)
                {
                    int cond = op >> 8 & 0xF;
                    bool isTaken = cond switch { 0 => _isZeroSet, 1 => !_isZeroSet, 2 => _isCarrySet, 3 => !_isCarrySet, _ => throw new NotSupportedException($"cond {cond}") };
                    if (isTaken)
                    {
                        next = (uint)(pc + 4 + (sbyte)(op & 0xFF) * 2);
                    }
                }
                else if ((op & 0xF800) == 0xE000)
                {
                    next = (uint)(pc + 4 + ((op & 0x7FF) << 21 >> 20));
                }
                else if ((op & 0xF800) == 0xF000)
                {
                    int off = (op & 0x7FF) << 12 | (Op(pc + 2) & 0x7FF) << 1;
                    if ((off & 0x400000) != 0)
                    {
                        off -= 0x800000;
                    }

                    uint target = (uint)(pc + 4 + off);
                    Assert.True(Stubs.ContainsKey(target), $"appel inattendu vers 0x{target:X}");
                    Stubs[target](this);
                    next = pc + 4;
                }
                else if ((op & 0xFF87) == 0x4780) // blx rm
                {
                    uint target = R[op >> 3 & 15] & ~1u;
                    Assert.True(Stubs.ContainsKey(target), $"appel indirect inattendu vers 0x{target:X}");
                    Stubs[target](this);
                }
                else if (op == 0x46C0)
                { }
                else
                {
                    throw new NotSupportedException($"instruction 0x{op:X4} at 0x{pc:X}");
                }

                pc = next;
            }
        }
    }

    // ------------------------------------------------------------------ Reusable TMs

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void ReusableTms_FoundOnGen4_AndRoundTrips(string name, bool isGen4)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.Equal(isGen4, ReusableTms.IsSupported(p));
        Assert.False(ReusableTms.IsEnabled(p));
        if (!isGen4)
        {
            Assert.Throws<NotSupportedException>(() => ReusableTms.SetEnabled(p, true));
            return;
        }

        byte[] original = Arm9(p);
        ReusableTms.Site site = ReusableTms.Find(original)!;
        int bne = BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(site.Offset));
        Assert.Equal(0xD1, bne >> 8); // bne
        // Just before: call to the "is an HM" test then cmp r0,#0.
        Assert.Equal(0x2800, BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(site.Offset - 2)));

        ReusableTms.SetEnabled(p, true);
        ReusableTms.SetEnabled(p, true);
        RomProject reloaded = Reload(p);
        Assert.True(ReusableTms.IsEnabled(reloaded));
        byte[] patched = Arm9(reloaded);
        Assert.Equal([site.Offset + 1], Diff(p, original, patched));
        int b = BinaryPrimitives.ReadUInt16LittleEndian(patched.AsSpan(site.Offset));
        Assert.Equal(0xE0, b >> 8); // b: always-taken jump
        // Same destination: b (11 bits) and bne (8 bits) with a small positive offset.
        Assert.Equal((sbyte)(bne & 0xFF), (b & 0x7FF) << 21 >> 21);

        ReusableTms.SetEnabled(reloaded, false);
        Assert.Empty(Diff(p, original, Arm9(reloaded)));
    }

    // ------------------------------------------------------------------ National Pokédex

    [Theory]
    [MemberData(nameof(AllRoms))]
    public void NationalDex_FoundOnGen4_AndRoundTrips(string name, bool isGen4)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(NationalDexAtStart.IsSupported(p)); // Gen 4 and Gen 5
        Assert.False(NationalDexAtStart.IsEnabled(p));
        if (!isGen4)
        {
            return; // see NationalDex_Gen5_RoundTrips
        }

        Assert.Null(NationalDexAtStart.FindGen5(Arm9(p)));
        var table = ScriptCommandTable.For(p.Game.Family);
        var originals = p.GetNarc(GameFile.Scripts).Files.Select(f => (byte[])f.Clone()).ToList();
        List<NationalDexAtStart.Site> sites = NationalDexAtStart.FindSites(p);
        NationalDexAtStart.Site site = Assert.Single(sites); // a single Pokédex hand-over
        Assert.Null(site.Block);
        var originalScript = ScriptFile.Parse(originals[site.File], table);

        NationalDexAtStart.SetEnabled(p, true);
        NationalDexAtStart.SetEnabled(p, true);
        RomProject reloaded = Reload(p);
        Assert.True(NationalDexAtStart.IsEnabled(reloaded));
        List<byte[]> files = reloaded.GetNarc(GameFile.Scripts).Files;
        // Only one file changes; it starts like the original, except the jump, and the block is appended at the end.
        Assert.Equal(originals.Count, files.Count);
        Assert.All(Enumerable.Range(0, files.Count).Where(i => i != site.File), i => Assert.Equal(originals[i], files[i]));
        byte[] before = originals[site.File];
        byte[] after = files[site.File];
        int block = before.Length;
        Assert.Equal(block + site.Length + 5 + 6, after.Length);
        Assert.Equal(before.AsSpan(0, site.Offset).ToArray(), after.AsSpan(0, site.Offset).ToArray());
        Assert.Equal(before.AsSpan(site.Offset + 6, block - site.Offset - 6).ToArray(), after.AsSpan(site.Offset + 6, block - site.Offset - 6).ToArray());
        Assert.Equal(before.AsSpan(site.Offset, site.Length).ToArray(), after.AsSpan(block, site.Length).ToArray());

        // The tweaked script decodes without error, the Pokédex hand-over is followed by the National Dex activation
        // (action 1), then the flow returns right after the replaced commands.
        var patched = ScriptFile.Parse(after, table);
        Assert.Equal(originalScript.Errors, patched.Errors);
        ScriptCommand jump = patched.Commands.Single(c => c.Offset == site.Offset);
        Assert.Equal(block, jump.ParamOffsets[0] + 4 + patched.ReadParam(jump, 0));
        var added = patched.Commands.Where(c => c.Offset >= block).ToList();
        ushort natDex = p.Game.Family == GameFamily.HeartGoldSoulSilver ? (ushort)0x1DD : (ushort)0x22D;
        ScriptCommand enable = Assert.Single(added, c => c.Opcode == natDex);
        Assert.Equal(1, patched.ReadParam(enable, 0));
        Assert.Equal(0x800C, patched.ReadParam(enable, 1));
        ScriptCommand back = added[^1];
        Assert.Equal(ScriptHook.JumpOpcode(4), back.Opcode);
        Assert.Equal(site.Offset + site.Length, back.ParamOffsets[0] + 4 + patched.ReadParam(back, 0));
        // All the original commands are still decoded (none became unreachable).
        var reachable = patched.Commands.Select(c => c.Offset).ToHashSet();
        Assert.All(originalScript.Commands.Where(c => c.Offset < site.Offset || c.Offset >= site.Offset + site.Length),
            c => Assert.Contains(c.Offset, reachable));

        NationalDexAtStart.SetEnabled(reloaded, false);
        RomProject restored = Reload(reloaded);
        Assert.False(NationalDexAtStart.IsEnabled(restored));
        Assert.Equal(before, restored.GetNarc(GameFile.Scripts)[site.File]);
    }

    [Theory]
    [MemberData(nameof(Gen5Roms))]
    public void NationalDex_Gen5_RoundTrips(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        Assert.True(NationalDexAtStart.IsSupported(p));
        Assert.False(NationalDexAtStart.IsEnabled(p));
        byte[] original = Arm9(p);
        NationalDexAtStart.Gen5Site site = NationalDexAtStart.FindGen5(original)!;
        Assert.False(site.IsPatched);
        // Just before: the setter (bit 0 of word +4 of the Pokédex save), then the getter "ldr r0,[r0,#4] ; lsls/lsrs:
        // bit 0".
        Assert.Equal(new byte[] { 0x42, 0x68, 0x01, 0x21, 0x8A, 0x43 }, original.AsSpan(site.Offset - 16, 6).ToArray());
        Assert.Equal(new byte[] { 0x40, 0x68, 0xC0, 0x07, 0xC0, 0x0F, 0x70, 0x47 }, original.AsSpan(site.Offset, 8).ToArray());
        var scripts = p.GetNarc(GameFile.Scripts).Files.Select(f => (byte[])f.Clone()).ToList();

        NationalDexAtStart.SetEnabled(p, true);
        NationalDexAtStart.SetEnabled(p, true); // idempotent
        RomProject reloaded = Reload(p);
        Assert.True(NationalDexAtStart.IsEnabled(reloaded));
        Assert.True(NationalDexAtStart.IsSupported(reloaded));
        byte[] patched = Arm9(reloaded);
        // The getter always answers "national": movs r0,#1 ; bx lr. Nothing else changes (neither the ARM9 nor the
        // scripts).
        Assert.Equal(Enumerable.Range(site.Offset, 4).ToList(), Diff(p, original, patched));
        Assert.Equal(new byte[] { 0x01, 0x20, 0x70, 0x47 }, patched.AsSpan(site.Offset, 4).ToArray());
        List<byte[]> files = reloaded.GetNarc(GameFile.Scripts).Files;
        Assert.Equal(scripts.Count, files.Count);
        Assert.All(Enumerable.Range(0, files.Count), i => Assert.Equal(scripts[i], files[i]));

        NationalDexAtStart.SetEnabled(reloaded, false);
        RomProject restored = Reload(reloaded);
        Assert.False(NationalDexAtStart.IsEnabled(restored));
        Assert.Empty(Diff(p, original, Arm9(restored)));
    }

    [Theory]
    [InlineData("black", (ushort)0x1D0, (ushort)0x1D2)]
    [InlineData("black2", (ushort)0x1C6, (ushort)0x1C6)]
    public void Gen5Scripts_PokedexCommandsHaveNoParameters(string name, ushort setNational, ushort upgrade)
    {
        // These commands (National Dex activation, Pokédex upgrade) read no parameter (checked in their functions);
        // before the fix, the tables gave them some and misaligned the rest of the script.
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var table = ScriptCommandTable.For(p.Game.Family);
        byte[] data = new byte[16];
        Assert.Empty(Assert.IsType<int[]>(table.ParameterSizes(setNational, data, 0)));
        Assert.Empty(Assert.IsType<int[]>(table.ParameterSizes(upgrade, data, 0)));
        Narc narc = p.GetNarc(GameFile.Scripts);
        int uses = 0;
        for (int i = 0; i < narc.Count; i++)
        {
            var script = ScriptFile.Parse(narc[i], table);
            uses += script.Commands.Count(c => c.Opcode == setNational || c.Opcode == upgrade);
        }

        Assert.True(uses > 0);
    }

    [Theory]
    [MemberData(nameof(Gen5Roms))]
    public void Gen5Tweaks_TogetherAndReversible(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] arm9 = Arm9(p);
        Assert.False(ReusableTms.IsSupported(p)); // already reusable in the game
        InstantText.SetEnabled(p, true);
        NationalDexAtStart.SetEnabled(p, true);
        RomProject q = Reload(p);
        Assert.True(InstantText.IsEnabled(q) && NationalDexAtStart.IsEnabled(q));
        InstantText.SetEnabled(q, false);
        NationalDexAtStart.SetEnabled(q, false);
        RomProject r = Reload(q);
        Assert.False(InstantText.IsEnabled(r) || NationalDexAtStart.IsEnabled(r));
        Assert.Empty(Diff(p, arm9, Arm9(r)));
    }

    [Theory]
    [InlineData("diamond")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    public void AllTweaks_TogetherAndReversible(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        byte[] arm9 = Arm9(p);
        InstantText.SetEnabled(p, true);
        ReusableTms.SetEnabled(p, true);
        NationalDexAtStart.SetEnabled(p, true);
        RomProject q = Reload(p);
        Assert.True(InstantText.IsEnabled(q) && ReusableTms.IsEnabled(q) && NationalDexAtStart.IsEnabled(q));
        InstantText.SetEnabled(q, false);
        ReusableTms.SetEnabled(q, false);
        NationalDexAtStart.SetEnabled(q, false);
        RomProject r = Reload(q);
        Assert.False(InstantText.IsEnabled(r) || ReusableTms.IsEnabled(r) || NationalDexAtStart.IsEnabled(r));
        Assert.Empty(Diff(p, arm9, Arm9(r)));
    }
}
