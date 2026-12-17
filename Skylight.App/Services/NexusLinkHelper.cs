using System;
using System.Text.RegularExpressions;

namespace Skylight.App.Services;

public sealed record ParsedNexusLink(
    string GameDomain,
    long ModId,
    long FileId,
    bool FromNxm,
    string NormalizedUrl,
    string RawLink);

public static class NexusLinkHelper
{
    public const string SkyrimDomain = "skyrimspecialedition";

    /// <summary>
    /// Accepts a Nexus Mods page link (nexusmods.com/skyrimspecialedition/mods/3863?tab=files&amp;file_id=123)
    /// or an nxm:// link (nxm://skyrimspecialedition/mods/3863/files/123?key=...&amp;expires=...).
    /// </summary>
    public static bool TryParse(string? input, out ParsedNexusLink? parsed, out string error)
    {
        parsed = null;
        error = string.Empty;
        var raw = (input ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            error = "Paste a Nexus Mods link or an nxm:// link first.";
            return false;
        }

        if (raw.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(raw, @"^nxm://([^/]+)/mods/(\d+)(?:/files/(\d+))?", RegexOptions.IgnoreCase);
            if (!m.Success)
            {
                error = "That nxm:// link is missing the mod number. Expected nxm://skyrimspecialedition/mods/<id>/files/<id>.";
                return false;
            }
            var domain = m.Groups[1].Value.ToLowerInvariant();
            if (domain != SkyrimDomain)
            {
                error = $"That link is for '{domain}'. Skylight only manages Skyrim Special Edition.";
                return false;
            }
            long modId = long.Parse(m.Groups[2].Value);
            long fileId = m.Groups[3].Success ? long.Parse(m.Groups[3].Value) : 0;
            parsed = new ParsedNexusLink(domain, modId, fileId, true, raw, raw);
            return true;
        }

        if (!Regex.IsMatch(raw, @"^[a-z][a-z0-9+.-]*://", RegexOptions.IgnoreCase))
            raw = "https://" + raw;

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            !(uri.Host.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase)))
        {
            error = "Use a nexusmods.com mod page link or an nxm:// link.";
            return false;
        }

        var segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int modsIdx = Array.FindIndex(segs, s => s.Equals("mods", StringComparison.OrdinalIgnoreCase));
        if (modsIdx < 0 || modsIdx + 1 >= segs.Length || !long.TryParse(segs[modsIdx + 1], out long urlModId) || urlModId <= 0)
        {
            error = "The link has no mod number. Example: https://www.nexusmods.com/skyrimspecialedition/mods/3863";
            return false;
        }

        var urlDomain = modsIdx > 0 ? segs[0].ToLowerInvariant() : SkyrimDomain;
        if (urlDomain != SkyrimDomain)
        {
            error = $"That link is for '{urlDomain}'. Skylight only manages Skyrim Special Edition.";
            return false;
        }

        long urlFileId = 0;
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var pair in query)
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0].Equals("file_id", StringComparison.OrdinalIgnoreCase))
                long.TryParse(kv[1], out urlFileId);
        }

        parsed = new ParsedNexusLink(urlDomain, urlModId, urlFileId, false,
            $"https://www.nexusmods.com/{urlDomain}/mods/{urlModId}", raw);
        return true;
    }
}

public sealed record MiniBrowserFile(long FileId, string Name, string FileName, string Version, string SizeDisplay);

public sealed record MiniBrowserTarget(
    string GameDomain,
    long ModId,
    long FileId,
    string ModName,
    string Author,
    string FileName,
    string Version,
    string SizeDisplay,
    string NormalizedUrl,
    string RawLink,
    bool FromNxm)
{
    public string FilesPageUrl => FileId > 0
        ? $"https://www.nexusmods.com/{GameDomain}/mods/{ModId}?tab=files&file_id={FileId}"
        : $"https://www.nexusmods.com/{GameDomain}/mods/{ModId}?tab=files";
}
