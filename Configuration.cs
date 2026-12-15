using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace GlamourerReleaseOrder;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary> Glamour dresser contents per character (content ID), remembered from the last time the dresser was opened. </summary>
    public Dictionary<ulong, HashSet<uint>> Dresser { get; set; } = new();

    /// <summary> Armoire contents per character, remembered from the last time the armoire was opened. </summary>
    public Dictionary<ulong, HashSet<uint>> Armoire { get; set; } = new();
}
