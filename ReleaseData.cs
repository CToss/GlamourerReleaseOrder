using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace GlamourerReleaseOrder;

/// <summary> A game patch, from the bundled Teamcraft patch table. </summary>
public sealed record PatchInfo(int Id, string Version, long Release, string Name)
{
    /// <summary> Used for items that are newer than the bundled data. </summary>
    public static readonly PatchInfo Unknown = new(int.MaxValue, "New", long.MaxValue, "Newer than bundled data");

    /// <summary> The expansion number, 2 for A Realm Reborn through 7 for Dawntrail. </summary>
    public int Major
        => Version.Length > 0 && char.IsDigit(Version[0]) ? Version[0] - '0' : 99;
}

/// <summary> Maps item IDs to the patch they were released in. </summary>
public sealed class ReleaseData
{
    private readonly Dictionary<uint, PatchInfo> _itemPatch = new();
    private readonly Dictionary<(char, uint), PatchInfo> _collectPatch = new();
    public readonly Dictionary<int, PatchInfo>  Patches    = new();

    public ReleaseData()
    {
        foreach (var cols in ReadTsv("patches.tsv"))
        {
            var id = int.Parse(cols[0], CultureInfo.InvariantCulture);
            Patches[id] = new PatchInfo(id, cols[1], long.Parse(cols[2], CultureInfo.InvariantCulture), cols[3]);
        }

        foreach (var cols in ReadTsv("item-patch.tsv"))
        {
            var item  = uint.Parse(cols[0], CultureInfo.InvariantCulture);
            var patch = int.Parse(cols[1], CultureInfo.InvariantCulture);
            if (Patches.TryGetValue(patch, out var info))
                _itemPatch[item] = info;
        }

        foreach (var cols in ReadTsv("collect-patch.tsv"))
        {
            var id    = uint.Parse(cols[1], CultureInfo.InvariantCulture);
            var patch = int.Parse(cols[2], CultureInfo.InvariantCulture);
            if (Patches.TryGetValue(patch, out var info))
                _collectPatch[(cols[0][0], id)] = info;
        }
    }

    /// <summary> Patch of a collectible: kind C (minion), M (mount), E (emote), O (orchestrion roll) or G (facewear). </summary>
    public PatchInfo GetCollectible(char kind, uint id)
        => _collectPatch.TryGetValue((kind, id), out var p) ? p : PatchInfo.Unknown;

    public PatchInfo Get(uint itemId)
        => _itemPatch.TryGetValue(itemId, out var p) ? p : PatchInfo.Unknown;

    private static IEnumerable<string[]> ReadTsv(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0)
                yield return line.Split('\t');
        }
    }
}
