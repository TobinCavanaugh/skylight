using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public sealed class NexusModInfo
{
    public long ModId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public long Endorsements { get; set; }
    public string DomainName { get; set; } = "skyrimspecialedition";
    public string PictureUrl { get; set; } = string.Empty;
}

public sealed class NexusModFileInfo
{
    public long FileId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public long SizeInBytes { get; set; }
    public string Description { get; set; } = string.Empty;
}

public sealed class NexusDownloadLink
{
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
}

public sealed record NxmLink(string GameDomain, long ModId, long FileId, string? Key, long? Expires, long? UserId);

public sealed class NexusModsClient : IDisposable
{
    private const string BaseUrl = "https://api.nexusmods.com/v1";
    private const string GraphQlUrl = "https://api.nexusmods.com/v2/graphql";
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public NexusModsClient(HttpClient? httpClient = null)
    {
        _ownsHttp = httpClient == null;
        _http = httpClient ?? new HttpClient();
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("SkylightModManager/1.0");
    }

    public static NxmLink? ParseNxmUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return null;

        var match = Regex.Match(
            uri.Trim(),
            @"^nxm://([^/]+)/mods/(\d+)/files/(\d+)(?:\?(.*))?$",
            RegexOptions.IgnoreCase);

        if (!match.Success)
            return null;

        var domain = match.Groups[1].Value;
        long modId = long.Parse(match.Groups[2].Value);
        long fileId = long.Parse(match.Groups[3].Value);
        string? key = null;
        long? expires = null;
        long? userId = null;

        var query = match.Groups[4].Value;
        if (!string.IsNullOrWhiteSpace(query))
        {
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var idx = pair.IndexOf('=');
                if (idx <= 0) continue;
                var k = Uri.UnescapeDataString(pair[..idx]);
                var v = Uri.UnescapeDataString(pair[(idx + 1)..]);
                if (k.Equals("key", StringComparison.OrdinalIgnoreCase)) key = v;
                else if (k.Equals("expires", StringComparison.OrdinalIgnoreCase) && long.TryParse(v, out var exp)) expires = exp;
                else if (k.Equals("user_id", StringComparison.OrdinalIgnoreCase) && long.TryParse(v, out var uid)) userId = uid;
            }
        }

        return new NxmLink(domain, modId, fileId, key, expires, userId);
    }

    public async Task<(bool Valid, string UserName, bool IsPremium)> ValidateApiKeyAsync(string apiKey, CancellationToken cancellationToken = default)
    {
        using var req = CreateRequest(HttpMethod.Get, $"{BaseUrl}/users/validate.json", apiKey);
        using var resp = await _http.SendAsync(req, cancellationToken);
        if (!resp.IsSuccessStatusCode)
            return (false, string.Empty, false);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var root = doc.RootElement;
        var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
        var premium = root.TryGetProperty("is_premium", out var p) && p.ValueKind == JsonValueKind.True;
        return (true, name, premium);
    }

    public async Task<NexusModInfo> GetModInfoAsync(string apiKey, string gameDomain, long modId, CancellationToken cancellationToken = default)
    {
        using var req = CreateRequest(HttpMethod.Get, $"{BaseUrl}/games/{gameDomain}/mods/{modId}.json", apiKey);
        using var resp = await _http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var root = doc.RootElement;
        return new NexusModInfo
        {
            ModId = modId,
            DomainName = gameDomain,
            Name = GetString(root, "name"),
            Summary = GetString(root, "summary"),
            Author = GetString(root, "author"),
            Version = GetString(root, "version"),
            Endorsements = root.TryGetProperty("endorsement_count", out var e) && e.TryGetInt64(out var ev) ? ev : 0,
            PictureUrl = GetString(root, "picture_url")
        };
    }

    public async Task<List<NexusModFileInfo>> GetModFilesAsync(string apiKey, string gameDomain, long modId, CancellationToken cancellationToken = default)
    {
        using var req = CreateRequest(HttpMethod.Get, $"{BaseUrl}/games/{gameDomain}/mods/{modId}/files.json", apiKey);
        using var resp = await _http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var files = new List<NexusModFileInfo>();
        if (!doc.RootElement.TryGetProperty("files", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return files;

        foreach (var item in arr.EnumerateArray())
        {
            files.Add(new NexusModFileInfo
            {
                FileId = item.TryGetProperty("file_id", out var fid) && fid.TryGetInt64(out var fidv) ? fidv : 0,
                Name = GetString(item, "name"),
                FileName = GetString(item, "file_name"),
                Version = GetString(item, "version"),
                CategoryName = GetString(item, "category_name"),
                SizeInBytes = item.TryGetProperty("size_in_bytes", out var sb) && sb.TryGetInt64(out var sbv) ? sbv : 0,
                Description = GetString(item, "description")
            });
        }

        return files;
    }

    public async Task<(List<NexusModInfo> Mods, int TotalCount)> SearchModsAsync(
        string query,
        string gameDomain = "skyrimspecialedition",
        string sortBy = "endorsements",
        int count = 15,
        int offset = 0,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        var filterObj = new JsonObject
        {
            ["gameDomainName"] = new JsonArray
            {
                new JsonObject { ["value"] = gameDomain, ["op"] = "EQUALS" }
            }
        };

        if (!string.IsNullOrWhiteSpace(query))
        {
            filterObj["name"] = new JsonArray
            {
                new JsonObject { ["value"] = query.Trim(), ["op"] = "WILDCARD" }
            };
        }

        string sortKey = sortBy.ToLowerInvariant() switch
        {
            "downloads" => "downloads",
            "updated" or "updatedat" => "updatedAt",
            "created" or "createdat" => "createdAt",
            _ => "endorsements"
        };

        var payload = new JsonObject
        {
            ["query"] = """
                query SearchMods($filter: ModsFilter, $sort: [ModsSort!], $count: Int, $offset: Int) {
                  mods(filter: $filter, sort: $sort, count: $count, offset: $offset) {
                    nodes {
                      modId
                      name
                      summary
                      version
                      author
                      endorsements
                      downloads
                    }
                    totalCount
                  }
                }
                """,
            ["variables"] = new JsonObject
            {
                ["filter"] = filterObj,
                ["sort"] = new JsonArray
                {
                    new JsonObject { [sortKey] = new JsonObject { ["direction"] = "DESC" } }
                },
                ["count"] = Math.Clamp(count, 1, 50),
                ["offset"] = Math.Max(0, offset)
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, GraphQlUrl)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.TryAddWithoutValidation("apikey", apiKey.Trim());

        using var resp = await _http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var modsEl = doc.RootElement.GetProperty("data").GetProperty("mods");
        int total = modsEl.TryGetProperty("totalCount", out var tc) && tc.TryGetInt32(out var tcv) ? tcv : 0;

        var results = new List<NexusModInfo>();
        if (modsEl.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
        {
            foreach (var n in nodes.EnumerateArray())
            {
                results.Add(new NexusModInfo
                {
                    ModId = n.TryGetProperty("modId", out var mid) && mid.TryGetInt64(out var mv) ? mv : 0,
                    DomainName = gameDomain,
                    Name = GetString(n, "name"),
                    Summary = GetString(n, "summary"),
                    Version = GetString(n, "version"),
                    Author = GetString(n, "author"),
                    Endorsements = n.TryGetProperty("endorsements", out var end) && end.TryGetInt64(out var ev) ? ev : 0
                });
            }
        }

        return (results, total);
    }

    public async Task<List<NexusModFileInfo>> GetModFilesGraphQlAsync(
        long modId,
        string gameDomain = "skyrimspecialedition",
        CancellationToken cancellationToken = default)
    {
        // Nexus gameId for skyrimspecialedition is 1704
        string gameId = gameDomain.Equals("skyrimspecialedition", StringComparison.OrdinalIgnoreCase) ? "1704" : "110";
        var payload = new JsonObject
        {
            ["query"] = """
                query GetFiles($modId: ID!, $gameId: ID!) {
                  modFiles(modId: $modId, gameId: $gameId) {
                    fileId
                    name
                    version
                    category
                    sizeInBytes
                    description
                  }
                }
                """,
            ["variables"] = new JsonObject
            {
                ["modId"] = modId.ToString(),
                ["gameId"] = gameId
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, GraphQlUrl)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };

        using var resp = await _http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var files = new List<NexusModFileInfo>();
        if (doc.RootElement.TryGetProperty("data", out var dataEl) &&
            dataEl.TryGetProperty("modFiles", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                long sizeBytes = 0;
                if (item.TryGetProperty("sizeInBytes", out var sb))
                {
                    if (sb.ValueKind == JsonValueKind.Number) sb.TryGetInt64(out sizeBytes);
                    else if (sb.ValueKind == JsonValueKind.String) long.TryParse(sb.GetString(), out sizeBytes);
                }

                files.Add(new NexusModFileInfo
                {
                    FileId = item.TryGetProperty("fileId", out var fid) && fid.TryGetInt64(out var fv) ? fv : 0,
                    Name = GetString(item, "name"),
                    FileName = GetString(item, "name"),
                    Version = GetString(item, "version"),
                    CategoryName = GetString(item, "category"),
                    SizeInBytes = sizeBytes,
                    Description = GetString(item, "description")
                });
            }
        }

        return files;
    }

    public async Task<List<NexusDownloadLink>> GetDownloadLinksAsync(
        string apiKey,
        string gameDomain,
        long modId,
        long fileId,
        string? nxmKey = null,
        long? nxmExpires = null,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}/games/{gameDomain}/mods/{modId}/files/{fileId}/download_link.json";
        if (!string.IsNullOrWhiteSpace(nxmKey) && nxmExpires.HasValue)
            url += $"?key={Uri.EscapeDataString(nxmKey)}&expires={nxmExpires.Value}";

        using var req = CreateRequest(HttpMethod.Get, url, apiKey);
        using var resp = await _http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var links = new List<NexusDownloadLink>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return links;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            links.Add(new NexusDownloadLink
            {
                Name = GetString(item, "name"),
                ShortName = GetString(item, "short_name"),
                Uri = GetString(item, "URI")
            });
        }

        return links;
    }

    public async Task<string> DownloadFileAsync(
        string url,
        string destinationFolder,
        string? fileName = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destinationFolder);
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        resp.EnsureSuccessStatusCode();

        var resolvedName = fileName;
        if (string.IsNullOrWhiteSpace(resolvedName))
            resolvedName = resp.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        if (string.IsNullOrWhiteSpace(resolvedName))
            resolvedName = Path.GetFileName(new Uri(url).AbsolutePath);
        if (string.IsNullOrWhiteSpace(resolvedName))
            resolvedName = $"mod_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.zip";

        var targetPath = Path.Combine(destinationFolder, SanitizeFileName(resolvedName));
        var totalBytes = resp.Content.Headers.ContentLength;

        await using var source = await resp.Content.ReadAsStreamAsync(cancellationToken);
        await using var dest = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);

        var buffer = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await dest.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            totalRead += read;
            if (totalBytes is > 0)
                progress?.Report((double)totalRead / totalBytes.Value * 100.0);
        }

        progress?.Report(100.0);
        return targetPath;
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string apiKey)
    {
        var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.TryAddWithoutValidation("apikey", apiKey.Trim());
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        return req;
    }

    private static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }
}

public sealed class PreparedArchiveInstall : IDisposable
{
    public string ArchivePath { get; init; } = string.Empty;
    public string TempExtractDir { get; init; } = string.Empty;
    public FomodPackage? FomodPackage { get; init; }

    public void Dispose()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(TempExtractDir) && Directory.Exists(TempExtractDir))
                Directory.Delete(TempExtractDir, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup failures
        }
    }
}

public static class ArchiveInstaller
{
    static ArchiveInstaller()
    {
        // SharpCompress 0.50+ defaults LZMA2 dictionary limit to 64 MiB, which rejects 64+ MB dictionary 7z Skyrim mods.
        DictionarySizeLimits.Lzma2 = 512L << 20;
        DictionarySizeLimits.Lzma = 512L << 20;
        DictionarySizeLimits.Rar5 = 512L << 20;
        DictionarySizeLimits.ZStandard = 512L << 20;
    }

    private static readonly HashSet<string> KnownDataSubfolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "meshes", "textures", "scripts", "skse", "sound", "music", "interface",
        "strings", "seq", "grass", "lodsettings", "shadersfx", "video", "source",
        "calientetools", "nemesis_engine", "dyndolod", "netscriptframework"
    };

    private static readonly HashSet<string> KnownDataExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".esp", ".esm", ".esl", ".bsa", ".ba2"
    };

    public static Task<PreparedArchiveInstall> PrepareArchiveAsync(
        string archivePath,
        string stagingRoot,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => PrepareArchive(archivePath, stagingRoot), cancellationToken);

    public static Task<ModEntry> CommitPreparedInstallAsync(
        PreparedArchiveInstall prepared,
        string stagingRoot,
        int nextPriority,
        IReadOnlySet<string>? fomodSelectedPluginIds = null,
        FomodEnvironmentContext? fomodEnv = null,
        string? overrideModName = null,
        long? nexusModId = null,
        long? nexusFileId = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => CommitPreparedInstall(
            prepared, stagingRoot, nextPriority, fomodSelectedPluginIds, fomodEnv,
            overrideModName, nexusModId, nexusFileId), cancellationToken);

    public static Task<ModEntry> InstallArchiveAsync(
        string archivePath,
        string stagingRoot,
        int nextPriority,
        string? overrideModName = null,
        long? nexusModId = null,
        long? nexusFileId = null,
        FomodEnvironmentContext? fomodEnv = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => InstallArchive(
            archivePath, stagingRoot, nextPriority, overrideModName, nexusModId, nexusFileId, fomodEnv), cancellationToken);

    public static PreparedArchiveInstall PrepareArchive(string archivePath, string stagingRoot)
    {
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Mod archive not found.", archivePath);

        Directory.CreateDirectory(stagingRoot);
        var tempExtract = Path.Combine(stagingRoot, ".tmp_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempExtract);

        try
        {
            using (var archive = ArchiveFactory.OpenArchive(archivePath))
            {
                foreach (var entry in archive.Entries.Where(e => !e.IsDirectory))
                {
                    entry.WriteToDirectory(tempExtract, new ExtractionOptions
                    {
                        ExtractFullPath = true,
                        Overwrite = true
                    });
                }
            }

            var fomod = FomodService.TryLoadPackage(tempExtract);
            return new PreparedArchiveInstall
            {
                ArchivePath = archivePath,
                TempExtractDir = tempExtract,
                FomodPackage = fomod
            };
        }
        catch
        {
            try
            {
                if (Directory.Exists(tempExtract))
                    Directory.Delete(tempExtract, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failures
            }
            throw;
        }
    }

    public static ModEntry CommitPreparedInstall(
        PreparedArchiveInstall prepared,
        string stagingRoot,
        int nextPriority,
        IReadOnlySet<string>? fomodSelectedPluginIds = null,
        FomodEnvironmentContext? fomodEnv = null,
        string? overrideModName = null,
        long? nexusModId = null,
        long? nexusFileId = null)
    {
        var fomodMeta = TryReadFomodInfo(prepared.TempExtractDir);

        var modName = !string.IsNullOrWhiteSpace(overrideModName)
            ? overrideModName.Trim()
            : !string.IsNullOrWhiteSpace(prepared.FomodPackage?.ModuleName)
                ? prepared.FomodPackage!.ModuleName
                : !string.IsNullOrWhiteSpace(fomodMeta.Name)
                    ? fomodMeta.Name!
                    : Path.GetFileNameWithoutExtension(prepared.ArchivePath);

        var folderName = MakeUniqueFolderName(stagingRoot, modName);
        var finalFolder = Path.Combine(stagingRoot, folderName);

        if (prepared.FomodPackage != null)
        {
            var selections = fomodSelectedPluginIds
                ?? FomodService.GetRecommendedSelections(prepared.FomodPackage, fomodEnv);
            FomodService.InstallSelectedFiles(prepared.FomodPackage, selections, finalFolder, fomodEnv);
        }
        else
        {
            var dataRoot = LocateDataRoot(prepared.TempExtractDir);
            CopyDirectory(dataRoot, finalFolder);
        }

        var mod = new ModEntry
        {
            Name = modName,
            Enabled = true,
            Priority = nextPriority,
            Version = prepared.FomodPackage?.Version ?? fomodMeta.Version ?? "1.0.0",
            Author = prepared.FomodPackage?.Author ?? fomodMeta.Author,
            Category = prepared.FomodPackage != null ? "FOMOD" : "Installed",
            SourcePath = finalFolder,
            NexusModId = nexusModId,
            NexusFileId = nexusFileId,
            ArchiveFileName = Path.GetFileName(prepared.ArchivePath),
            InstalledAtUtc = DateTimeOffset.UtcNow
        };

        ConflictAnalyzer.RefreshModStats(mod);
        return mod;
    }

    public static ModEntry InstallArchive(
        string archivePath,
        string stagingRoot,
        int nextPriority,
        string? overrideModName = null,
        long? nexusModId = null,
        long? nexusFileId = null,
        FomodEnvironmentContext? fomodEnv = null)
    {
        using var prepared = PrepareArchive(archivePath, stagingRoot);
        return CommitPreparedInstall(
            prepared,
            stagingRoot,
            nextPriority,
            fomodSelectedPluginIds: null,
            fomodEnv: fomodEnv,
            overrideModName: overrideModName,
            nexusModId: nexusModId,
            nexusFileId: nexusFileId);
    }

    public static string LocateDataRoot(string extractedRoot)
    {
        // Check if current root already looks like Skyrim Data content
        if (LooksLikeSkyrimDataRoot(extractedRoot))
            return extractedRoot;

        // Check for a direct "Data" subfolder
        var directData = Path.Combine(extractedRoot, "Data");
        if (Directory.Exists(directData) && LooksLikeSkyrimDataRoot(directData))
            return directData;

        // Unwrap single-folder wrapper hierarchies (e.g., ModName-1.0/Data/...)
        var current = extractedRoot;
        for (int depth = 0; depth < 3; depth++)
        {
            var files = Directory.GetFiles(current);
            var dirs = Directory.GetDirectories(current)
                .Where(d => !Path.GetFileName(d).Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (files.Length == 0 && dirs.Length == 1)
            {
                current = dirs[0];
                if (LooksLikeSkyrimDataRoot(current))
                    return current;
                var nestedData = Path.Combine(current, "Data");
                if (Directory.Exists(nestedData))
                    return nestedData;
            }
            else
            {
                break;
            }
        }

        return current;
    }

    private static bool LooksLikeSkyrimDataRoot(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            if (KnownDataExtensions.Contains(Path.GetExtension(file)))
                return true;
        }

        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            if (KnownDataSubfolders.Contains(Path.GetFileName(sub)))
                return true;
        }

        return false;
    }

    private static (string? Name, string? Author, string? Version) TryReadFomodInfo(string root)
    {
        try
        {
            var infoFile = Directory.EnumerateFiles(root, "info.xml", SearchOption.AllDirectories).FirstOrDefault();
            if (infoFile == null)
                return default;

            var doc = XDocument.Load(infoFile);
            var fomod = doc.Root;
            return (
                fomod?.Element("Name")?.Value?.Trim(),
                fomod?.Element("Author")?.Value?.Trim(),
                fomod?.Element("Version")?.Value?.Trim()
            );
        }
        catch
        {
            return default;
        }
    }

    private static string MakeUniqueFolderName(string root, string desiredName)
    {
        var clean = desiredName;
        foreach (var c in Path.GetInvalidFileNameChars())
            clean = clean.Replace(c, '_');
        clean = clean.Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(clean))
            clean = "Mod";

        var candidate = clean;
        int suffix = 2;
        while (Directory.Exists(Path.Combine(root, candidate)))
            candidate = $"{clean}_{suffix++}";

        return candidate;
    }

    public static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            var destParent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(destParent))
                Directory.CreateDirectory(destParent);
            File.Copy(file, dest, overwrite: true);
        }
    }
}
