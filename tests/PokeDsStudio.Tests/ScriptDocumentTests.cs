using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Tests;

/// <summary>Editing of the script files: added, removed and moved commands, recomputed addresses.</summary>
public class ScriptDocumentTests
{
    private static readonly ScriptCommandTable s_platinum = ScriptCommandTable.For(GameFamily.Platinum);

    // Script 1: 60 (lock), 16 jump over "61" to 02. Script 2: movement 5E 00FF → movement data, 5F (wait), 02.
    private static readonly byte[] s_sample =
    [
        0x06, 0, 0, 0, // script 1 at 0x0A
        0x0C, 0, 0, 0, // script 2 at 0x14
        0x13, 0xFD,
        0x60, 0, // 0x0A
        0x16, 0, 0x02, 0, 0, 0, // 0x0C: jump to 0x14
        0x61, 0, // 0x12
        0x5E, 0, 0xFF, 0, 0x04, 0, 0, 0, // 0x14: movement at 0x20
        0x5F, 0, 0x02, 0, // 0x1C
        0x0C, 0, 0x03, 0, 0xFE, 0, 0, 0, // 0x20
    ];

    private static string? Rom(string name)
    {
        string? dir = Environment.GetEnvironmentVariable("POKEDS_ROM_DIR");
        return TestRoms.Accept(string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, name + ".nds"));
    }

    private static ScriptDocument Sample()
    {
        return ScriptDocument.Parse(s_sample, s_platinum)!;
    }

    [Fact]
    public void UnchangedDocument_GivesTheSameBytes()
    {
        ScriptDocument doc = Sample();
        Assert.True(doc.CanRestructure);
        Assert.Equal(2, doc.Entries.Count);
        ScriptMovementNode movement = Assert.Single(doc.Nodes.OfType<ScriptMovementNode>());
        Assert.Equal((0x0C, 3), (movement.Steps[0].Code, movement.Steps[0].Count));
        Assert.Equal(s_sample, doc.ToBytes());
        Assert.DoesNotContain(doc.Check(), i => i.Level == ScriptIssueLevel.Error);
    }

    [Fact]
    public void InsertedCommand_MovesTheAddresses()
    {
        ScriptDocument doc = Sample();
        doc.InsertAfter(doc.Entries[0], doc.CreateCommand(0x03, 30, 0x800C));
        ScriptDocument again = ScriptDocument.Parse(doc.ToBytes(), s_platinum)!;
        Assert.Equal([0x60, 0x03, 0x16, 0x5E, 0x5F, 0x02], again.Commands.Select(c => (int)c.Opcode));
        var movement = (ScriptCommandNode)again.Entries[1];
        Assert.Equal(0x5E, movement.Opcode);
        Assert.Equal(0, movement.Target!.Offset % 4);
        Assert.Equal(3, ((ScriptMovementNode)movement.Target).Steps[0].Count);
    }

    [Fact]
    public void InsertBefore_ChangesTheStartOfTheScript()
    {
        ScriptDocument doc = Sample();
        ScriptCommandNode added = doc.CreateCommand(0x60);
        doc.InsertBefore(doc.Entries[1], added);
        Assert.Same(added, doc.Entries[1]);
        Assert.Same(added, doc.Commands.Single(c => c.Opcode == 0x16).Target);
    }

    [Fact]
    public void RemovedCommand_RedirectsToTheNextOne()
    {
        ScriptDocument doc = Sample();
        ScriptNode first = doc.Entries[0];
        Assert.True(doc.Remove(first));
        Assert.Equal(0x16, ((ScriptCommandNode)doc.Entries[0]).Opcode);
        Assert.Equal(s_sample.Length, doc.ToBytes().Length); // 2 bytes removed, 2 bytes of padding before the movement
    }

    [Fact]
    public void MovedCommand_KeepsTheStartOfTheBlocks()
    {
        ScriptDocument doc = Sample();
        ScriptNode wait = doc.Commands.Single(c => c.Opcode == 0x5F);
        Assert.True(doc.MoveUp(wait));
        Assert.Same(wait, doc.Entries[1]);
        Assert.True(doc.MoveDown(wait));
        Assert.Equal(s_sample, doc.ToBytes());
    }

    [Fact]
    public void AddedScript_GetsTheNextNumber()
    {
        ScriptDocument doc = Sample();
        Assert.Equal(3, doc.AddScript(doc.CreateCommand(0x60), doc.CreateCommand(0x61), doc.CreateCommand(0x02)));
        ScriptDocument again = ScriptDocument.Parse(doc.ToBytes(), s_platinum)!;
        Assert.Equal(3, again.Entries.Count);
        Assert.Equal(3, again.Reachable(again.Entries[2]).Count);
    }

    [Fact]
    public void Check_FindsWhatWouldCrash()
    {
        ScriptDocument doc = Sample();
        Assert.True(doc.Remove(doc.Commands.Last()));
        Assert.Contains(doc.Check(), i => i.Level == ScriptIssueLevel.Error); // the script runs into the movement
        doc = Sample();
        doc.InsertAfter(doc.Entries[0], doc.CreateCommand(0x16));
        Assert.Contains(doc.Check(), i => i.Level == ScriptIssueLevel.Error); // jump without a destination
    }

    /// <summary>
    /// Every script file is written back identically; then, with a command added at the start of every script, all the
    /// commands, values and movements are still found in the same order.
    /// </summary>
    [Theory]
    [InlineData("diamond")]
    [InlineData("pearl")]
    [InlineData("platinum")]
    [InlineData("heartgold")]
    [InlineData("soulsilver")]
    [InlineData("black")]
    [InlineData("white")]
    [InlineData("black2")]
    [InlineData("white2")]
    public void EveryFile_SurvivesAnInsertion(string name)
    {
        if (Rom(name) is not { } path)
        {
            return;
        }

        var p = RomProject.Open(path);
        var table = ScriptCommandTable.For(p.Game.Family);
        Narc scripts = p.GetNarc(GameFile.Scripts);
        int files = 0;
        int locked = 0;
        int lockedWithoutError = 0;
        for (int i = 0; i < scripts.Count; i++)
        {
            if (ScriptDocument.Parse(scripts[i], table) is not { } doc)
            {
                continue;
            }

            files++;
            if (!doc.CanRestructure)
            {
                locked++;
                lockedWithoutError += ScriptFile.Parse(scripts[i], table).Errors == 0 ? 1 : 0;
                continue;
            }

            Assert.DoesNotContain(doc.Check(), x => x.Level == ScriptIssueLevel.Error);
            string[] before = [.. doc.Nodes.Select(Describe)];
            var added = new HashSet<ScriptNode>();
            foreach (ScriptNode entry in doc.Entries.Distinct().ToList())
            {
                ScriptCommandNode command = doc.CreateCommand(0x00);
                doc.InsertBefore(entry, command);
                added.Add(command);
            }

            byte[] bytes = doc.ToBytes();
            ScriptDocument again = ScriptDocument.Parse(bytes, table)!;
            Assert.Equal(before, doc.Nodes.Where(n => !added.Contains(n)).Select(Describe));
            Assert.Equal(doc.Commands.Select(Describe), again.Commands.Select(Describe));
            Assert.Equal(doc.Entries.Select(e => e.Offset), again.Entries.Select(e => e.Offset));
        }

        Assert.InRange(files, 300, 1500);
        Assert.True(lockedWithoutError == 0, $"{locked} locked files, {lockedWithoutError} without a decoding error");
    }

    private static string Describe(ScriptNode node)
    {
        return node switch
        {
            ScriptCommandNode c => $"{c.Opcode:X4} " + string.Join(",", c.Values.Where((_, i) => i != c.TargetIndex)),
            ScriptMovementNode m => "M " + string.Join(",", m.Steps.Select(s => $"{s.Code}x{s.Count}")),
            ScriptDataNode d => "D " + Convert.ToHexString(d.Bytes),
            _ => "",
        };
    }
}
