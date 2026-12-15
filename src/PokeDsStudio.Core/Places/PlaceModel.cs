using System.Buffers.Binary;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Places;

/// <summary>Kind of a value of a special place.</summary>
public enum PlaceFieldKind
{
    /// <summary>Plain number value.</summary>
    Number,
    /// <summary>Species number, shown with its name.</summary>
    Species,
    /// <summary>Item number, shown with its name.</summary>
    Item,
    /// <summary>Move number, shown with its name.</summary>
    Move,
    /// <summary>Choice from a short list (<see cref="PlaceField.Options"/>).</summary>
    Option,
}

/// <summary>Role of a value within its row: some must stay consistent with each other.</summary>
public enum PlaceRole
{
    /// <summary>Value with no consistency constraint on the rest of its row.</summary>
    None,
    /// <summary>Minimum level of the row.</summary>
    MinLevel,
    /// <summary>Maximum level of the row.</summary>
    MaxLevel,
    /// <summary>Single level of the row.</summary>
    Level,
    /// <summary>Gender value of the row.</summary>
    Gender,
    /// <summary>Move of the row.</summary>
    Move,
}

/// <summary>Place in the ROM where the data is located: file, file of an archive, overlay or ARM9.</summary>
internal sealed record PlaceSource(string? Path, int Index, GameFile? Shared = null)
{
    /// <summary>File of an archive that other editors also modify (scripts): always go through the project.</summary>
    public static PlaceSource Game(GameFile file, int index)
    {
        return new(null, index, file);
    }

    public static PlaceSource File(string path)
    {
        return new(path, -1);
    }

    public static PlaceSource Narc(string path, int index)
    {
        return new(path, index);
    }

    public static PlaceSource Overlay(int id)
    {
        return new(null, id);
    }

    public static PlaceSource Arm9 { get; } = new(null, -1);
}

/// <summary>An editable value: a 1-, 2- or 4-byte number at a known position.</summary>
public sealed class PlaceField
{
    internal PlaceField(PlaceSource source, ReadOnlySpan<byte> data, int offset, int size, string label, PlaceFieldKind kind, int min, int max)
    {
        Source = source;
        Offset = offset;
        Size = size;
        Label = label;
        Kind = kind;
        Min = min;
        Max = max;
        Value = Original = Read(data, offset, size);
    }

    internal PlaceSource Source { get; }
    internal int Offset { get; }
    internal int Size { get; }

    /// <summary>Other places in the same file where the same value is written.</summary>
    internal IReadOnlyList<int> Copies { get; set; } = [];

    /// <summary>Label of the value shown to the user.</summary>
    public string Label { get; }

    /// <summary>Kind of the value: number, species, item or move.</summary>
    public PlaceFieldKind Kind { get; }

    /// <summary>Smallest value allowed.</summary>
    public int Min { get; }

    /// <summary>Largest value allowed.</summary>
    public int Max { get; }

    /// <summary>Labels of the choices (<see cref="PlaceFieldKind.Option"/>).</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>Role of the value within its row, used to keep related values consistent.</summary>
    public PlaceRole Role { get; init; }

    /// <summary>Draw weight: values of the same group share 100% (null: not a weight).</summary>
    public string? ShareGroup { get; init; }

    /// <summary>Current value. Prefer <see cref="PlaceRow.Set"/>, which keeps the row consistent.</summary>
    public int Value { get; internal set; }

    /// <summary>Value as first read from the ROM, before any edit.</summary>
    public int Original { get; private set; }

    /// <summary>True if the current value differs from the original one.</summary>
    public bool IsModified
    {
        get
        {
            return Value != Original;
        }
    }

    internal void MarkSaved()
    {
        Original = Value;
    }

    private static int Read(ReadOnlySpan<byte> d, int o, int size)
    {
        return size switch
        {
            1 => d[o],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(d[o..]),
            _ => BinaryPrimitives.ReadInt32LittleEndian(d[o..]),
        };
    }

    internal void Write(Span<byte> d)
    {
        // An out-of-range original value (empty row…) is still allowed as long as it is left untouched.
        if (Value != Original && (Value < Min || Value > Max))
        {
            throw new InvalidOperationException($"{Label} : {Value} n'est pas entre {Min} et {Max}.");
        }

        WriteAt(d, Offset);
        foreach (int copy in Copies)
        {
            WriteAt(d, copy);
        }
    }

    private void WriteAt(Span<byte> d, int offset)
    {
        switch (Size)
        {
            case 1:
            {
                d[offset] = (byte)Value;
                break;
            }
            case 2:
            {
                BinaryPrimitives.WriteUInt16LittleEndian(d[offset..], (ushort)Value);
                break;
            }
            default:
            {
                BinaryPrimitives.WriteInt32LittleEndian(d[offset..], Value);
                break;
            }
        }
    }
}

/// <summary>A row: an encounter slot, a prize, a treasure…</summary>
public sealed class PlaceRow
{
    internal PlaceRow(string label, params PlaceField[] fields)
    {
        Label = label;
        Fields = fields;
    }

    /// <summary>Label of the row shown to the user.</summary>
    public string Label { get; }

    /// <summary>Game text line that mentions the prize and its price (HGSS Game Corner), rewritten on save.</summary>
    internal MenuCaption? Caption { get; init; }

    /// <summary>Editable values of the row.</summary>
    public IReadOnlyList<PlaceField> Fields { get; }

    /// <summary>True if at least one field of the row was modified.</summary>
    public bool IsModified
    {
        get
        {
            return Fields.Any(f => f.IsModified);
        }
    }

    /// <summary>Species → (possible gender, moves at the row's level); Pokéwalker only.</summary>
    internal Func<int, int, (byte GenderRatio, IReadOnlyList<int> Moves)>? SpeciesInfo { get; init; }

    /// <summary>First field of the row that holds a species, or null if there is none.</summary>
    public PlaceField? Species
    {
        get
        {
            return Fields.FirstOrDefault(f => f.Kind == PlaceFieldKind.Species);
        }
    }

    /// <summary>
    /// Changes a value while keeping the row consistent: min level ≤ max; in the Pokéwalker, a new species gets
    /// a possible gender and the moves it knows at that level.
    /// </summary>
    public void Set(PlaceField field, int value)
    {
        if (!Fields.Contains(field))
        {
            throw new ArgumentException("Cette valeur n'appartient pas à la ligne.", nameof(field));
        }

        field.Value = Math.Clamp(value, field.Min, field.Max);
        if (field.Role == PlaceRole.MinLevel && Fields.FirstOrDefault(f => f.Role == PlaceRole.MaxLevel) is { } max && max.Value < field.Value)
        {
            max.Value = field.Value;
        }

        if (field.Role == PlaceRole.MaxLevel && Fields.FirstOrDefault(f => f.Role == PlaceRole.MinLevel) is { } min && min.Value > field.Value)
        {
            min.Value = field.Value;
        }

        if (field.Kind == PlaceFieldKind.Species && SpeciesInfo is not null && field.Value > 0)
        {
            if (!field.IsModified)
            {
                // Back to the original species: its gender and moves too.
                foreach (PlaceField f in Fields.Where(f => f.Role is PlaceRole.Gender or PlaceRole.Move))
                {
                    f.Value = f.Original;
                }

                return;
            }

            int level = Fields.FirstOrDefault(f => f.Role == PlaceRole.Level)?.Value ?? 1;
            (byte ratio, IReadOnlyList<int> moves) = SpeciesInfo(field.Value, level);
            if (Fields.FirstOrDefault(f => f.Role == PlaceRole.Gender) is { } gender)
            {
                gender.Value = ratio switch { 255 => 2, 254 => 1, 0 => 0, _ => gender.Value == 2 ? 0 : gender.Value };
            }

            int m = 0;
            foreach (PlaceField f in Fields.Where(f => f.Role == PlaceRole.Move))
            {
                f.Value = moves.ElementAtOrDefault(m++);
            }
        }
    }

    /// <summary>Restores the values read from the ROM.</summary>
    public void Reset()
    {
        foreach (PlaceField f in Fields)
        {
            f.Value = f.Original;
        }
    }
}

/// <summary>A block of rows of a place ("Arbres ordinaires", "Matin"…).</summary>
public sealed record PlaceSection(string Title, string? Note, IReadOnlyList<PlaceRow> Rows)
{
    /// <summary>The game identifies each row by its Pokémon: two rows cannot have the same one.</summary>
    public bool HasDistinctSpecies { get; init; }
}

/// <summary>Line <paramref name="Line"/> of text bank <paramref name="Bank"/>.</summary>
internal sealed record MenuCaption(int Bank, int Line);

/// <summary>A place in the list: area, Safari Zone sector, route…</summary>
public sealed record PlaceGroup(string Name, string Detail, IReadOnlyList<PlaceSection> Sections)
{
    /// <summary>All rows of all sections of the place.</summary>
    public IEnumerable<PlaceRow> Rows
    {
        get
        {
            return Sections.SelectMany(s => s.Rows);
        }
    }

    /// <summary>True if at least one row of the place was modified.</summary>
    public bool IsModified
    {
        get
        {
            return Rows.Any(r => r.IsModified);
        }
    }
}

/// <summary>What a table can provide to the randomizer.</summary>
public enum PlaceContent
{
    /// <summary>Pokémon the randomizer can replace.</summary>
    Pokemon,
    /// <summary>Prizes the randomizer can replace.</summary>
    Prizes,
    /// <summary>Trees (such as Headbutt trees) the randomizer can handle.</summary>
    Trees,
    /// <summary>Other content that is not randomized as Pokémon, prizes or trees.</summary>
    Other,
}

/// <summary>A family of places: Headbutt, Safari Zone, Underground…</summary>
public sealed record PlaceTable(string Name, string Help, PlaceContent Content, IReadOnlyList<PlaceGroup> Groups)
{
    /// <summary>All rows of all places of the table.</summary>
    public IEnumerable<PlaceRow> Rows
    {
        get
        {
            return Groups.SelectMany(g => g.Rows);
        }
    }

    /// <summary>Number of places of the table that contain at least one modification.</summary>
    public int ModifiedCount
    {
        get
        {
            return Groups.Count(g => g.IsModified);
        }
    }

    /// <summary>Probability of a weight, in % (null if the value is not a weight).</summary>
    public double? Share(PlaceField field)
    {
        if (field.ShareGroup is null)
        {
            return null;
        }

        int total = Rows.SelectMany(r => r.Fields).Where(f => f.ShareGroup == field.ShareGroup).Sum(f => f.Value);
        return total == 0 ? 0 : field.Value * 100.0 / total;
    }
}
