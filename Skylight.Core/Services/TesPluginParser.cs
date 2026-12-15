using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public static class TesPluginParser
{
    private const uint FlagEsm = 0x00000001;
    private const uint FlagEsl = 0x00000200;

    private static readonly HashSet<string> BaseGamePlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "Skyrim.esm",
        "Update.esm",
        "Dawnguard.esm",
        "HearthFires.esm",
        "Dragonborn.esm"
    };

    public static PluginEntry ParseFile(string filePath, string? modId = null, string? modName = null, bool enabled = true)
    {
        var fileName = Path.GetFileName(filePath);
        var ext = Path.GetExtension(fileName);

        var entry = new PluginEntry
        {
            FileName = fileName,
            ModId = modId,
            ModName = modName,
            Enabled = enabled,
            IsBaseGame = BaseGamePlugins.Contains(fileName),
            IsMaster = ext.Equals(".esm", StringComparison.OrdinalIgnoreCase),
            IsLight = ext.Equals(".esl", StringComparison.OrdinalIgnoreCase)
        };

        if (!File.Exists(filePath))
            return entry;

        try
        {
            using var stream = File.OpenRead(filePath);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);

            if (stream.Length < 24)
                return entry;

            var recordType = Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (recordType != "TES4")
                return entry;

            var dataSize = reader.ReadUInt32();
            var flags = reader.ReadUInt32();
            reader.ReadBytes(12); // formID (4) + versionControlInfo (4) + formVersion/unknown (4)

            if ((flags & FlagEsm) != 0)
                entry.IsMaster = true;
            if ((flags & FlagEsl) != 0)
                entry.IsLight = true;

            var endOfHeader = Math.Min(stream.Length, 24L + dataSize);
            uint? extendedSize = null;

            while (stream.Position + 6 <= endOfHeader)
            {
                var subType = Encoding.ASCII.GetString(reader.ReadBytes(4));
                var rawSize = reader.ReadUInt16();
                var subSize = extendedSize.HasValue ? (int)extendedSize.Value : rawSize;
                extendedSize = null;

                if (subType == "XXXX" && rawSize == 4 && stream.Position + 4 <= endOfHeader)
                {
                    extendedSize = reader.ReadUInt32();
                    continue;
                }

                if (subSize < 0 || stream.Position + subSize > endOfHeader)
                    break;

                var data = reader.ReadBytes(subSize);
                switch (subType)
                {
                    case "CNAM":
                        entry.Author = ReadNullTerminatedString(data);
                        break;
                    case "SNAM":
                        entry.Description = ReadNullTerminatedString(data);
                        break;
                    case "MAST":
                        var master = ReadNullTerminatedString(data);
                        if (!string.IsNullOrWhiteSpace(master))
                            entry.Masters.Add(master);
                        break;
                }
            }
        }
        catch
        {
            // Keep extension-derived defaults if header is malformed
        }

        return entry;
    }

    private static string ReadNullTerminatedString(byte[] bytes)
    {
        var nullIndex = Array.IndexOf(bytes, (byte)0);
        var length = nullIndex >= 0 ? nullIndex : bytes.Length;
        return Encoding.UTF8.GetString(bytes, 0, length).Trim();
    }
}
