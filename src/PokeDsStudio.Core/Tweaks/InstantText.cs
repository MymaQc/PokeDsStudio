using PokeDsStudio.Core.Items;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Instant text: each text page is displayed at once (Gen 4: DP, Pt, HGSS; Gen 5: BW, B2W2).
/// <para>
/// <b>Gen 4.</b> The game prints text with a task called every frame ("RunTextPrinter"): it draws ONE character
/// (result "printed"), copies the window to VRAM, then waits for the next frame. The delay between two characters comes
/// from the "text speed" option (slow/medium/fast function → 8/4/1 frames).
/// </para>
/// <para>
/// Two tweaks in the ARM9, found by pattern:
/// <list type="number">
/// <item>the options function returns 1 ("fast" speed) whatever the setting;</item>
/// <item>the print task is rewritten (same size, same address, same literal) to chain characters
/// within the same frame as long as the renderer returns "printed". It stops as before on anything else: waiting for
/// the A button (end of page, scrolling), pause, callback or end of text. The window is copied to VRAM once if at least
/// one character was drawn, including right before the end of the text.</item>
/// </list>
/// The game's speed 0 ("instant" printing of menus) is NOT used: it ignores A button waits and
/// returns a printer ID (8) that scripts cannot wait on — the game would freeze.
/// </para>
/// <para>
/// <b>Gen 5.</b> The text printer ("PRINT_STREAM") can already show several characters per frame: a negative wait −N
/// means "N characters per frame, no wait" (this is how the "fast" speed works, −2).
/// It stops by itself on A button waits, scrolling, callbacks and end of text. The function that
/// converts the "text speed" option into a wait (<c>table[option]</c>, table {3, 1, −2, −4, 6}) is tweaked in the
/// ARM9 to return −127 whatever the setting: the whole page is shown in the same frame. Only 4 instructions
/// change (same size, literal kept): <c>cmp r0,#5 ; bcc ; movs r0,#4 ; … ; ldrsb r0,[r1,r0]</c> become
/// <c>movs r0,#127 ; negs r0,r0 ; nop ; … ; nop</c>. −127 fits in a signed byte: callers that store the wait
/// in a byte read it back intact.
/// </para>
/// </summary>
public static class InstantText
{
    /// <summary>Original delays (frames per character) for the slow and medium speeds.</summary>
    private const int SlowDelay = 8;
    private const int MidDelay = 4;

    /// <summary>
    /// Options function: <c>push {r3,lr}; bl speed; cmp r0,#0; bne; movs r0,#8; pop; cmp r0,#1; bne; movs r0,#4; pop;
    /// movs r0,#1; pop</c>. The "??" bytes 10 and 18 are the slow and medium delays.
    /// </summary>
    private const string DelayPattern = "08 B5 ?? ?? ?? ?? 00 28 01 D1 ?? 20 08 BD 01 28 01 D1 ?? 20 08 BD 01 20 08 BD";

    /// <summary>Parameters of the print task (offsets in the printer structure and called functions).</summary>
    internal sealed record PrinterParams(
        int LiteralImm, int CallbackResult, int CallbackParam, int Fg, int Bg, int Shadow, int Callback, int Id,
        int GenerateColors, int Render, int CopyToVram, int Destroy);

    /// <summary>Sites found in the decompressed ARM9.</summary>
    internal sealed record Gen4Sites(int Delay, bool IsDelayPatched, int Printer, PrinterParams Params, bool IsPrinterPatched)
    {
        public bool IsEnabled
        {
            get
            {
                return IsDelayPatched && IsPrinterPatched;
            }
        }
    }

    /// <summary>Size of the print task (without the literal that follows it).</summary>
    internal const int PrinterSize = 0x68;

    /// <summary>True if the text printing code was recognized in this ROM.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Game.Generation switch
        {
            4 => FindGen4(p.GetArm9View()) is not null,
            5 => FindGen5(p.GetArm9View()) is not null,
            _ => false,
        };
    }

    /// <summary>True if the instant text patch is currently applied.</summary>
    public static bool IsEnabled(RomProject p)
    {
        return p.Game.Generation switch
        {
            4 => FindGen4(p.GetArm9View()) is { IsEnabled: true },
            5 => FindGen5(p.GetArm9View()) is { IsPatched: true },
            _ => false,
        };
    }

    /// <summary>Enables or disables instant text (disabling restores the original bytes exactly).</summary>
    public static void SetEnabled(RomProject p, bool isEnabled)
    {
        if (p.Game.Generation == 5)
        {
            SetEnabledGen5(p, isEnabled);
            return;
        }

        Gen4Sites sites = (p.Game.Generation == 4 ? FindGen4(p.GetArm9View()) : null)
            ?? throw new NotSupportedException("Texte instantané non pris en charge pour cette ROM (code d'impression introuvable).");
        if (sites.IsDelayPatched == isEnabled && sites.IsPrinterPatched == isEnabled)
        {
            return;
        }

        p.Rom.DecompressArm9();
        byte[] arm9 = p.Rom.Arm9;
        arm9[sites.Delay + 10] = (byte)(isEnabled ? 1 : SlowDelay);
        arm9[sites.Delay + 18] = (byte)(isEnabled ? 1 : MidDelay);
        byte[] code = isEnabled ? EmitPatched(sites.Printer, sites.Params) : EmitOriginal(sites.Printer, sites.Params);
        code.CopyTo(arm9, sites.Printer);
    }

    // ------------------------------------------------------------------ Gen 5

    /// <summary>Wait returned once tweaked: 127 characters per frame (a whole page).</summary>
    internal const int Gen5Wait = -127;

    /// <summary>
    /// End of the original "wait according to option" function: <c>cmp r0,#5 ; bcc +0 ; movs r0,#4 ; ldr r1,=table ;
    /// ldrsb r0,[r1,r0] ; pop {r3,pc}</c>. It starts 14 bytes earlier with <c>push {r3,lr} ; ldr r0,=… ; ldr
    /// r0,[r0]</c> and two calls (save → options → speed).
    /// </summary>
    private const string Gen5Original = "05 28 00 D3 04 20 ?? 49 08 56 08 BD";

    /// <summary>Same end, tweaked: <c>movs r0,#127 ; negs r0,r0 ; nop ; ldr r1,=table ; nop ; pop
    /// {r3,pc}</c>.</summary>
    private const string Gen5Patched = "7F 20 40 42 C0 46 ?? 49 C0 46 08 BD";

    private const string Gen5Prologue = "08 B5 ?? 48 00 68";

    /// <summary>Gen 5 site: offset of the <c>cmp r0,#5</c> (or of its replacement) in the decompressed ARM9.</summary>
    internal sealed record Gen5Site(int Offset, bool IsPatched);

    internal static Gen5Site? FindGen5(byte[] arm9)
    {
        Gen5Site? found = null;
        foreach ((string pattern, bool isPatched) in new[] { (Gen5Original, false), (Gen5Patched, true) })
        {
            foreach (int o in Thumb.FindAll(arm9, pattern))
            {
                int start = o - 14;
                if (start < 0 || !Thumb.Matches(arm9, start, Gen5Prologue)
                    || Thumb.BlTarget(arm9, start + 6) is null || Thumb.BlTarget(arm9, start + 10) is null)
                {
                    continue;
                }

                if (found is not null)
                {
                    return null; // ambiguous: touch nothing
                }

                found = new Gen5Site(o, isPatched);
            }
        }

        return found;
    }

    private static void SetEnabledGen5(RomProject p, bool isEnabled)
    {
        Gen5Site site = FindGen5(p.GetArm9View())
            ?? throw new NotSupportedException("Texte instantané non pris en charge pour cette ROM (vitesse du texte introuvable).");
        if (site.IsPatched == isEnabled)
        {
            return;
        }

        p.Rom.DecompressArm9();
        byte[] arm9 = p.Rom.Arm9;
        string code = isEnabled ? Gen5Patched : Gen5Original;
        // All bytes except the "ldr r1,=table" (offset 6-7), identical in both forms.
        string[] bytes = code.Split(' ');
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != "??")
            {
                arm9[site.Offset + i] = Convert.ToByte(bytes[i], 16);
            }
        }
    }

    // ------------------------------------------------------------------ Search

    internal static Gen4Sites? FindGen4(byte[] arm9)
    {
        // Options function: unique, original delays (8, 4) or tweaked (1, 1).
        var delays = Thumb.FindAll(arm9, DelayPattern)
            .Where(o => Thumb.BlTarget(arm9, o + 2) is not null
                && (arm9[o + 10], arm9[o + 18]) is (SlowDelay, MidDelay) or (1, 1))
            .ToList();
        if (delays.Count != 1)
        {
            return null;
        }

        // Print task: same start in both forms (only the push differs), validated by re-emitting the whole code.
        (int Offset, PrinterParams Params, bool IsPatched)? printer = null;
        foreach (int o in Thumb.FindAll(arm9, "?? B5 ?? 48 0C 1C 00 78 00 28 ?? D1 20 1C ?? 30 00 78 00 28 ?? D1", 4))
        {
            if (o + PrinterSize + 4 > arm9.Length)
            {
                continue;
            }

            foreach (bool isPatched in new[] { false, true })
            {
                PrinterParams? prm = isPatched ? ReadPatched(arm9, o) : ReadOriginal(arm9, o);
                if (prm is null)
                {
                    continue;
                }

                byte[] code = isPatched ? EmitPatched(o, prm) : EmitOriginal(o, prm);
                if (!arm9.AsSpan(o, PrinterSize).SequenceEqual(code))
                {
                    continue;
                }

                if (printer is not null)
                {
                    return null; // ambiguous: touch nothing
                }

                printer = (o, prm, isPatched);
            }
        }

        if (printer is not { } pr)
        {
            return null;
        }

        int d = delays[0];
        return new Gen4Sites(d, arm9[d + 10] == 1, pr.Offset, pr.Params, pr.IsPatched);
    }

    private static PrinterParams? ReadOriginal(byte[] a, int o)
    {
        return Read(a, o,
            cbResult: 0x0E, param: 0x18, colors: 0x1A, callback: 0x3E, id: 0x50,
            gen: 0x20, render: 0x26, copy: 0x3A, destroy: 0x54);
    }

    private static PrinterParams? ReadPatched(byte[] a, int o)
    {
        return Read(a, o,
            cbResult: 0x0E, param: 0x18, colors: 0x1A, callback: 0x4A, id: 0x5C,
            gen: 0x20, render: 0x28, copy: 0x3C, destroy: 0x60);
    }

    private static PrinterParams? Read(byte[] a, int o, int cbResult, int param, int colors, int callback, int id,
        int gen, int render, int copy, int destroy)
    {
        if (Thumb.BlTarget(a, o + gen) is not { } g || Thumb.BlTarget(a, o + render) is not { } r
            || Thumb.BlTarget(a, o + copy) is not { } c || Thumb.BlTarget(a, o + destroy) is not { } d)
        {
            return null;
        }

        int Imm5(int at)
        {
            return (Thumb.U16(a, o + at) >> 6) & 0x1F;
        }

        return new PrinterParams(
            LiteralImm: a[o + 2],
            CallbackResult: a[o + cbResult],
            CallbackParam: Imm5(param) * 2,
            Fg: Imm5(colors), Bg: Imm5(colors + 2), Shadow: Imm5(colors + 4),
            Callback: Imm5(callback) * 4,
            Id: a[o + id],
            GenerateColors: g, Render: r, CopyToVram: c, Destroy: d);
    }

    // ------------------------------------------------------------------ Code

    /// <summary>Original code of the print task (identical in DP, Pt and HGSS apart from offsets).</summary>
    internal static byte[] EmitOriginal(int at, PrinterParams p)
    {
        var e = new Emitter(at);
        e.Op(0xB510);                                  // 00 push {r4,lr}
        e.Op(0x4800 | p.LiteralImm);                   // 02 ldr r0,=pause
        e.Op(0x1C0C);                                  // 04 adds r4,r1,#0
        e.Op(0x7800);                                  // 06 ldrb r0,[r0]
        e.Op(0x2800);                                  // 08 cmp r0,#0
        e.Branch(0xD1, 0x66);                          // 0A bne end
        e.Op(0x1C20);                                  // 0C adds r0,r4,#0
        e.Op(0x3000 | p.CallbackResult);               // 0E adds r0,#callback result
        e.Op(0x7800);                                  // 10 ldrb r0,[r0]
        e.Op(0x2800);                                  // 12 cmp r0,#0
        e.Branch(0xD1, 0x5A);                          // 14 bne callback only
        e.Op(0x2000);                                  // 16 movs r0,#0
        e.Op(StrhR0R4(p.CallbackParam));               // 18 strh r0,[r4,#callback parameter]
        EmitColors(e, p);                              // 1A ldrb r0..r2 ; 20 bl colors
        e.Op(0x1C20);                                  // 24 adds r0,r4,#0
        e.Bl(p.Render);                                // 26 bl render
        e.Op(0x2800);                                  // 2A cmp r0,#0
        e.Branch(0xD0, 0x38);                          // 2C beq printed
        e.Op(0x2801);                                  // 2E cmp r0,#1
        e.Branch(0xD0, 0x50);                          // 30 beq finished
        e.Op(0x2803);                                  // 32 cmp r0,#3
        e.Branch(0xD0, 0x3E);                          // 34 beq update
        e.Op(0xBD10);                                  // 36 pop {r4,pc}
        e.Op(0x6860);                                  // 38 ldr r0,[r4,#4] (window)
        e.Bl(p.CopyToVram);                            // 3A bl copy to VRAM
        e.Op(LdrR2R4(p.Callback));                     // 3E ldr r2,[r4,#callback]
        e.Op(0x2A00);                                  // 40 cmp r2,#0
        e.Branch(0xD0, 0x66);                          // 42 beq end
        e.Op(LdrhR1R4(p.CallbackParam));               // 44 ldrh r1,[r4,#parameter]
        e.Op(0x1C20);                                  // 46 adds r0,r4,#0
        e.Op(0x4790);                                  // 48 blx r2
        e.Op(0x3400 | p.CallbackResult);               // 4A adds r4,#callback result
        e.Op(0x7020);                                  // 4C strb r0,[r4]
        e.Op(0xBD10);                                  // 4E pop {r4,pc}
        e.Op(0x3400 | p.Id);                           // 50 adds r4,#id
        e.Op(0x7820);                                  // 52 ldrb r0,[r4]
        e.Bl(p.Destroy);                               // 54 bl task destruction
        e.Op(0xBD10);                                  // 58 pop {r4,pc}
        e.Op(LdrhR1R4(p.CallbackParam));               // 5A ldrh r1,[r4,#parameter]
        e.Op(LdrR2R4(p.Callback));                     // 5C ldr r2,[r4,#callback]
        e.Op(0x1C20);                                  // 5E adds r0,r4,#0
        e.Op(0x4790);                                  // 60 blx r2
        e.Op(0x3400 | p.CallbackResult);               // 62 adds r4,#callback result
        e.Op(0x7020);                                  // 64 strb r0,[r4]
        e.Op(0xBD10);                                  // 66 pop {r4,pc}
        return e.Done();
    }

    /// <summary>
    /// Tweaked version: loops on the renderer as long as it returns "printed" (0), r5 = at least one character drawn.
    /// Results: 1 = finished (optional copy then destruction), 3 = update (callback), other = nothing.
    /// </summary>
    internal static byte[] EmitPatched(int at, PrinterParams p)
    {
        var e = new Emitter(at);
        e.Op(0xB538);                                  // 00 push {r3,r4,r5,lr}
        e.Op(0x4800 | p.LiteralImm);                   // 02 ldr r0,=pause
        e.Op(0x1C0C);                                  // 04 adds r4,r1,#0
        e.Op(0x7800);                                  // 06 ldrb r0,[r0]
        e.Op(0x2800);                                  // 08 cmp r0,#0
        e.Branch(0xD1, 0x5A);                          // 0A bne end
        e.Op(0x1C20);                                  // 0C adds r0,r4,#0
        e.Op(0x3000 | p.CallbackResult);               // 0E adds r0,#callback result
        e.Op(0x7800);                                  // 10 ldrb r0,[r0]
        e.Op(0x2800);                                  // 12 cmp r0,#0
        e.Branch(0xD1, 0x4A);                          // 14 bne callback
        e.Op(0x2000);                                  // 16 movs r0,#0
        e.Op(StrhR0R4(p.CallbackParam));               // 18 strh r0,[r4,#callback parameter]
        EmitColors(e, p);                              // 1A ldrb r0..r2 ; 20 bl colors
        e.Op(0x2500);                                  // 24 movs r5,#0
        e.Op(0x1C20);                                  // 26 loop: adds r0,r4,#0
        e.Bl(p.Render);                                // 28 bl render
        e.Op(0x2800);                                  // 2C cmp r0,#0
        e.Branch(0xD1, 0x34);                          // 2E bne not_printed
        e.Op(0x2501);                                  // 30 movs r5,#1
        e.Jump(0x26);                                  // 32 b loop
        e.Op(0x2D00);                                  // 34 not_printed: cmp r5,#0
        e.Branch(0xD0, 0x42);                          // 36 beq no_copy
        e.Op(0x1C05);                                  // 38 adds r5,r0,#0
        e.Op(0x6860);                                  // 3A ldr r0,[r4,#4] (window)
        e.Bl(p.CopyToVram);                            // 3C bl copy to VRAM
        e.Op(0x1C28);                                  // 40 adds r0,r5,#0
        e.Op(0x2801);                                  // 42 no_copy: cmp r0,#1
        e.Branch(0xD0, 0x5C);                          // 44 beq finished
        e.Op(0x2803);                                  // 46 cmp r0,#3
        e.Branch(0xD1, 0x5A);                          // 48 bne end
        e.Op(LdrR2R4(p.Callback));                     // 4A callback: ldr r2,[r4,#callback]
        e.Op(0x2A00);                                  // 4C cmp r2,#0
        e.Branch(0xD0, 0x5A);                          // 4E beq end
        e.Op(LdrhR1R4(p.CallbackParam));               // 50 ldrh r1,[r4,#parameter]
        e.Op(0x1C20);                                  // 52 adds r0,r4,#0
        e.Op(0x4790);                                  // 54 blx r2
        e.Op(0x3400 | p.CallbackResult);               // 56 adds r4,#callback result
        e.Op(0x7020);                                  // 58 strb r0,[r4]
        e.Op(0xBD38);                                  // 5A end: pop {r3,r4,r5,pc}
        e.Op(0x3400 | p.Id);                           // 5C finished: adds r4,#id
        e.Op(0x7820);                                  // 5E ldrb r0,[r4]
        e.Bl(p.Destroy);                               // 60 bl task destruction
        e.Op(0xBD38);                                  // 64 pop {r3,r4,r5,pc}
        e.Op(0x46C0);                                  // 66 nop (mov r8,r8)
        return e.Done();
    }

    private static void EmitColors(Emitter e, PrinterParams p)
    {
        e.Op(0x7800 | p.Fg << 6 | 4 << 3 | 0);         // ldrb r0,[r4,#fg]
        e.Op(0x7800 | p.Bg << 6 | 4 << 3 | 1);         // ldrb r1,[r4,#bg]
        e.Op(0x7800 | p.Shadow << 6 | 4 << 3 | 2);     // ldrb r2,[r4,#shadow]
        e.Bl(p.GenerateColors);
    }

    private static int StrhR0R4(int offset)
    {
        return 0x8000 | (offset / 2) << 6 | 4 << 3;
    }

    private static int LdrhR1R4(int offset)
    {
        return 0x8800 | (offset / 2) << 6 | 4 << 3 | 1;
    }

    private static int LdrR2R4(int offset)
    {
        return 0x6800 | (offset / 4) << 6 | 4 << 3 | 2;
    }

    /// <summary>Minimal assembler: 16-bit instructions, branches by offset relative to the start of the
    /// function.</summary>
    private sealed class Emitter(int at)
    {
        private readonly byte[] _code = new byte[PrinterSize];
        private int _pos;

        public void Op(int op)
        {
            Thumb.W16(_code, _pos, op);
            _pos += 2;
        }

        /// <summary>Conditional branch (high byte 0xD0..0xDD) to <paramref name="target"/> (offset within the
        /// function).</summary>
        public void Branch(int high, int target)
        {
            int delta = (target - (_pos + 4)) / 2;
            if (delta is < -128 or > 127)
            {
                throw new InvalidOperationException("Branchement hors de portée.");
            }

            Op(high << 8 | delta & 0xFF);
        }

        public void Jump(int target)
        {
            Op(0xE000 | ((target - (_pos + 4)) / 2) & 0x7FF);
        }

        /// <summary><c>bl</c> to an absolute offset in the ARM9.</summary>
        public void Bl(int target)
        {
            (int h1, int h2) = Thumb.EncodeBl(at + _pos, target);
            Op(h1);
            Op(h2);
        }

        public byte[] Done()
        {
            return _pos == PrinterSize ? _code : throw new InvalidOperationException("Taille de code inattendue.");
        }
    }
}
