using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Skylight.Core.Models;

namespace Skylight.Core.Services;

public enum FomodGroupType
{
    SelectExactlyOne,
    SelectAtMostOne,
    SelectAtLeastOne,
    SelectAny,
    SelectAll
}

public enum FomodPluginType
{
    Required,
    Optional,
    Recommended,
    NotUsable,
    CouldBeUsable
}

public sealed class FomodFileInstall
{
    public string Source { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public int Priority { get; set; }
    public bool IsFolder { get; set; }
    public bool AlwaysInstall { get; set; }
    public bool InstallIfUsable { get; set; }
}

public sealed class FomodFlagSetter
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public sealed class FomodFlagDependency
{
    public string Flag { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public sealed class FomodFileDependency
{
    public string File { get; set; } = string.Empty;
    public string State { get; set; } = "Active"; // Active, Inactive, Missing
}

public sealed class FomodCompositeDependency
{
    public string Operator { get; set; } = "And"; // And | Or
    public List<FomodFlagDependency> FlagDependencies { get; } = new();
    public List<FomodFileDependency> FileDependencies { get; } = new();
    public List<FomodCompositeDependency> Nested { get; } = new();
}

public sealed class FomodPattern
{
    public FomodCompositeDependency Dependencies { get; set; } = new();
    public FomodPluginType Type { get; set; } = FomodPluginType.Optional;
}

public sealed class FomodPluginOption
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? ImagePath { get; set; }
    public FomodPluginType DefaultType { get; set; } = FomodPluginType.Optional;
    public FomodCompositeDependency? TypeDependencyRoot { get; set; }
    public List<FomodPattern> Patterns { get; } = new();
    public List<FomodFileInstall> Files { get; } = new();
    public List<FomodFlagSetter> ConditionFlags { get; } = new();
}

public sealed class FomodGroup
{
    public string Name { get; set; } = string.Empty;
    public FomodGroupType Type { get; set; } = FomodGroupType.SelectAny;
    public List<FomodPluginOption> Plugins { get; } = new();
}

public sealed class FomodStep
{
    public string Name { get; set; } = string.Empty;
    public FomodCompositeDependency? Visible { get; set; }
    public List<FomodGroup> Groups { get; } = new();
}

public sealed class FomodConditionalPattern
{
    public FomodCompositeDependency Dependencies { get; set; } = new();
    public List<FomodFileInstall> Files { get; } = new();
}

public sealed class FomodPackage
{
    public string ExtractedRoot { get; set; } = string.Empty;
    public string ContentBaseRoot { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;
    public string? Author { get; set; }
    public string? Version { get; set; }
    public string? Description { get; set; }
    public string? ModuleImagePath { get; set; }
    public List<FomodFileInstall> RequiredInstallFiles { get; } = new();
    public List<FomodStep> Steps { get; } = new();
    public List<FomodConditionalPattern> ConditionalFileInstalls { get; } = new();
}

public sealed class FomodEnvironmentContext
{
    private readonly HashSet<string> _activePlugins;
    private readonly HashSet<string> _inactivePlugins;
    private readonly string? _gameDataPath;

    public FomodEnvironmentContext(AppSettings? settings, IEnumerable<PluginEntry>? plugins)
    {
        _gameDataPath = settings?.GameDataPath;
        _activePlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _inactivePlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (plugins != null)
        {
            foreach (var p in plugins)
            {
                if (p.Enabled)
                    _activePlugins.Add(p.FileName);
                else
                    _inactivePlugins.Add(p.FileName);
            }
        }
    }

    public bool IsFileDependencySatisfied(FomodFileDependency dep)
    {
        var fileName = Path.GetFileName(dep.File.Replace('\\', '/'));
        bool isActive = _activePlugins.Contains(fileName);
        bool isInactive = _inactivePlugins.Contains(fileName);
        bool existsInData = !string.IsNullOrWhiteSpace(_gameDataPath) &&
                            File.Exists(Path.Combine(_gameDataPath, dep.File.Replace('/', Path.DirectorySeparatorChar)));

        return dep.State.ToLowerInvariant() switch
        {
            "active" => isActive || existsInData,
            "inactive" => isInactive || (!isActive && existsInData),
            "missing" => !isActive && !isInactive && !existsInData,
            _ => true
        };
    }
}

public static class FomodService
{
    public static string? FindModuleConfigPath(string extractedRoot)
    {
        if (string.IsNullOrWhiteSpace(extractedRoot) || !Directory.Exists(extractedRoot))
            return null;

        return Directory.EnumerateFiles(extractedRoot, "ModuleConfig.xml", SearchOption.AllDirectories)
            .FirstOrDefault(p => Path.GetFileName(Path.GetDirectoryName(p) ?? string.Empty)
                .Equals("fomod", StringComparison.OrdinalIgnoreCase));
    }

    public static FomodPackage? TryLoadPackage(string extractedRoot)
    {
        var configPath = FindModuleConfigPath(extractedRoot);
        if (configPath == null)
            return null;

        var fomodDir = Path.GetDirectoryName(configPath)!;
        var contentBase = Path.GetDirectoryName(fomodDir) ?? extractedRoot;

        var doc = XDocument.Load(configPath);
        var root = doc.Root ?? throw new InvalidOperationException("Invalid FOMOD ModuleConfig.xml.");

        var pkg = new FomodPackage
        {
            ExtractedRoot = extractedRoot,
            ContentBaseRoot = contentBase,
            ModuleName = ElementByLocalName(root, "moduleName")?.Value?.Trim() ?? Path.GetFileName(contentBase),
            ModuleImagePath = ResolveRelativeAsset(contentBase, ElementByLocalName(root, "moduleImage")?.Attribute("path")?.Value)
        };

        var infoPath = Path.Combine(fomodDir, "info.xml");
        if (File.Exists(infoPath))
        {
            try
            {
                var infoRoot = XDocument.Load(infoPath).Root;
                if (infoRoot != null)
                {
                    var infoName = ElementByLocalName(infoRoot, "Name")?.Value?.Trim();
                    if (!string.IsNullOrWhiteSpace(infoName))
                        pkg.ModuleName = infoName;
                    pkg.Author = ElementByLocalName(infoRoot, "Author")?.Value?.Trim();
                    pkg.Version = ElementByLocalName(infoRoot, "Version")?.Value?.Trim();
                    pkg.Description = ElementByLocalName(infoRoot, "Description")?.Value?.Trim();
                }
            }
            catch
            {
                // Optional info.xml
            }
        }

        var reqEl = ElementByLocalName(root, "requiredInstallFiles");
        if (reqEl != null)
            pkg.RequiredInstallFiles.AddRange(ParseFileList(reqEl));

        var stepsEl = ElementByLocalName(root, "installSteps");
        if (stepsEl != null)
        {
            var rawSteps = ElementsByLocalName(stepsEl, "installStep")
                .Select(s => ParseStep(s, contentBase))
                .ToList();

            var stepOrder = stepsEl.Attribute("order")?.Value;
            if (string.Equals(stepOrder, "Ascending", StringComparison.OrdinalIgnoreCase))
                rawSteps = rawSteps.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            else if (string.Equals(stepOrder, "Descending", StringComparison.OrdinalIgnoreCase))
                rawSteps = rawSteps.OrderByDescending(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

            pkg.Steps.AddRange(rawSteps);
        }

        var condEl = ElementByLocalName(root, "conditionalFileInstalls");
        var patternsEl = condEl != null ? ElementByLocalName(condEl, "patterns") : null;
        if (patternsEl != null)
        {
            foreach (var pat in ElementsByLocalName(patternsEl, "pattern"))
            {
                var depEl = ElementByLocalName(pat, "dependencies");
                var filesEl = ElementByLocalName(pat, "files");
                if (depEl == null || filesEl == null) continue;

                var cp = new FomodConditionalPattern
                {
                    Dependencies = ParseDependencies(depEl)
                };
                cp.Files.AddRange(ParseFileList(filesEl));
                pkg.ConditionalFileInstalls.Add(cp);
            }
        }

        return pkg;
    }

    public static bool EvaluateDependency(
        FomodCompositeDependency? dep,
        IReadOnlyDictionary<string, string> flags,
        FomodEnvironmentContext? env = null)
    {
        if (dep == null)
            return true;

        var checks = new List<bool>();
        foreach (var fd in dep.FlagDependencies)
        {
            flags.TryGetValue(fd.Flag, out var currentVal);
            checks.Add(string.Equals(currentVal ?? string.Empty, fd.Value, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var fileDep in dep.FileDependencies)
        {
            checks.Add(env == null || env.IsFileDependencySatisfied(fileDep));
        }

        foreach (var nested in dep.Nested)
        {
            checks.Add(EvaluateDependency(nested, flags, env));
        }

        if (checks.Count == 0)
            return true;

        return dep.Operator.Equals("Or", StringComparison.OrdinalIgnoreCase)
            ? checks.Any(c => c)
            : checks.All(c => c);
    }

    public static FomodPluginType ResolvePluginType(
        FomodPluginOption plugin,
        IReadOnlyDictionary<string, string> flags,
        FomodEnvironmentContext? env = null)
    {
        foreach (var pat in plugin.Patterns)
        {
            if (EvaluateDependency(pat.Dependencies, flags, env))
                return pat.Type;
        }
        return plugin.DefaultType;
    }

    public static Dictionary<string, string> ComputeFlags(
        FomodPackage package,
        IReadOnlySet<string> selectedPluginIds,
        FomodEnvironmentContext? env = null,
        int upToExclusiveStepIndex = int.MaxValue)
    {
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < package.Steps.Count && i < upToExclusiveStepIndex; i++)
        {
            var step = package.Steps[i];
            if (!EvaluateDependency(step.Visible, flags, env))
                continue;

            foreach (var group in step.Groups)
            {
                foreach (var plugin in group.Plugins)
                {
                    if (!selectedPluginIds.Contains(plugin.Id))
                        continue;

                    foreach (var setter in plugin.ConditionFlags)
                        flags[setter.Name] = setter.Value;
                }
            }
        }
        return flags;
    }

    public static HashSet<string> GetRecommendedSelections(FomodPackage package, FomodEnvironmentContext? env = null)
    {
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var step in package.Steps)
        {
            if (!EvaluateDependency(step.Visible, flags, env))
                continue;

            foreach (var group in step.Groups)
            {
                var defaultIds = GetDefaultSelectionsForGroup(group, flags, env);
                foreach (var id in defaultIds)
                {
                    selected.Add(id);
                    var plugin = group.Plugins.FirstOrDefault(p => p.Id == id);
                    if (plugin != null)
                    {
                        foreach (var f in plugin.ConditionFlags)
                            flags[f.Name] = f.Value;
                    }
                }
            }
        }

        return selected;
    }

    public static List<string> GetDefaultSelectionsForGroup(
        FomodGroup group,
        IReadOnlyDictionary<string, string> flags,
        FomodEnvironmentContext? env = null)
    {
        var resolved = group.Plugins
            .Select(p => (Plugin: p, Type: ResolvePluginType(p, flags, env)))
            .ToList();

        var usable = resolved.Where(x => x.Type != FomodPluginType.NotUsable).ToList();
        var picks = new List<string>();

        switch (group.Type)
        {
            case FomodGroupType.SelectAll:
                picks.AddRange(usable.Select(x => x.Plugin.Id));
                break;

            case FomodGroupType.SelectExactlyOne:
                var exact = usable.FirstOrDefault(x => x.Type is FomodPluginType.Required or FomodPluginType.Recommended);
                if (exact.Plugin != null)
                    picks.Add(exact.Plugin.Id);
                else if (usable.Count > 0)
                    picks.Add(usable[0].Plugin.Id);
                break;

            case FomodGroupType.SelectAtMostOne:
                var atMost = usable.FirstOrDefault(x => x.Type is FomodPluginType.Required or FomodPluginType.Recommended);
                if (atMost.Plugin != null)
                    picks.Add(atMost.Plugin.Id);
                break;

            case FomodGroupType.SelectAtLeastOne:
                picks.AddRange(usable.Where(x => x.Type is FomodPluginType.Required or FomodPluginType.Recommended).Select(x => x.Plugin.Id));
                if (picks.Count == 0 && usable.Count > 0)
                    picks.Add(usable[0].Plugin.Id);
                break;

            case FomodGroupType.SelectAny:
                picks.AddRange(usable.Where(x => x.Type is FomodPluginType.Required or FomodPluginType.Recommended).Select(x => x.Plugin.Id));
                break;
        }

        return picks;
    }

    public static void InstallSelectedFiles(
        FomodPackage package,
        IReadOnlySet<string> selectedPluginIds,
        string targetStagingFolder,
        FomodEnvironmentContext? env = null)
    {
        Directory.CreateDirectory(targetStagingFolder);

        var flags = ComputeFlags(package, selectedPluginIds, env);
        var entries = new List<FomodFileInstall>();

        entries.AddRange(package.RequiredInstallFiles);

        foreach (var step in package.Steps)
        {
            if (!EvaluateDependency(step.Visible, flags, env))
                continue;

            foreach (var group in step.Groups)
            {
                foreach (var plugin in group.Plugins)
                {
                    var pType = ResolvePluginType(plugin, flags, env);
                    bool selected = selectedPluginIds.Contains(plugin.Id);

                    foreach (var file in plugin.Files)
                    {
                        if (selected || file.AlwaysInstall || (file.InstallIfUsable && pType != FomodPluginType.NotUsable))
                            entries.Add(file);
                    }
                }
            }
        }

        foreach (var cond in package.ConditionalFileInstalls)
        {
            if (EvaluateDependency(cond.Dependencies, flags, env))
                entries.AddRange(cond.Files);
        }

        // Apply entries ordered by Priority ascending so higher priority overwrites lower priority
        int seq = 0;
        var ordered = entries
            .Select(e => (Entry: e, Seq: seq++))
            .OrderBy(x => x.Entry.Priority)
            .ThenBy(x => x.Seq);

        foreach (var (entry, _) in ordered)
        {
            var srcRel = entry.Source.TrimStart('\\', '/').Replace('/', Path.DirectorySeparatorChar);
            var srcPath = Path.Combine(package.ContentBaseRoot, srcRel);
            var destRel = NormalizeDestination(entry.Destination, srcRel, entry.IsFolder);
            var destPath = string.IsNullOrWhiteSpace(destRel)
                ? targetStagingFolder
                : Path.Combine(targetStagingFolder, destRel.Replace('/', Path.DirectorySeparatorChar));

            if (entry.IsFolder || Directory.Exists(srcPath))
            {
                if (Directory.Exists(srcPath))
                    ArchiveInstaller.CopyDirectory(srcPath, destPath);
            }
            else if (File.Exists(srcPath))
            {
                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrWhiteSpace(parent))
                    Directory.CreateDirectory(parent);
                File.Copy(srcPath, destPath, overwrite: true);
            }
        }
    }

    private static string NormalizeDestination(string destination, string sourceRel, bool isFolder)
    {
        var raw = string.IsNullOrWhiteSpace(destination)
            ? (isFolder ? string.Empty : Path.GetFileName(sourceRel))
            : destination.Replace('\\', '/').TrimStart('/');

        if (raw.Equals("Data", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        if (raw.StartsWith("Data/", StringComparison.OrdinalIgnoreCase))
            raw = raw[5..];

        return raw.Trim('/');
    }

    private static FomodStep ParseStep(XElement stepEl, string contentBase)
    {
        var step = new FomodStep
        {
            Name = stepEl.Attribute("name")?.Value?.Trim() ?? "Options"
        };

        var visibleEl = ElementByLocalName(stepEl, "visible");
        if (visibleEl != null)
            step.Visible = ParseDependencies(visibleEl);

        var groupsEl = ElementByLocalName(stepEl, "optionalFileGroups");
        if (groupsEl != null)
        {
            var groups = ElementsByLocalName(groupsEl, "group")
                .Select(g => ParseGroup(g, contentBase))
                .ToList();

            var order = groupsEl.Attribute("order")?.Value;
            if (string.Equals(order, "Ascending", StringComparison.OrdinalIgnoreCase))
                groups = groups.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            else if (string.Equals(order, "Descending", StringComparison.OrdinalIgnoreCase))
                groups = groups.OrderByDescending(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();

            step.Groups.AddRange(groups);
        }

        return step;
    }

    private static FomodGroup ParseGroup(XElement groupEl, string contentBase)
    {
        var typeStr = groupEl.Attribute("type")?.Value ?? "SelectAny";
        var groupType = Enum.TryParse<FomodGroupType>(typeStr, ignoreCase: true, out var parsed)
            ? parsed
            : FomodGroupType.SelectAny;

        var group = new FomodGroup
        {
            Name = groupEl.Attribute("name")?.Value?.Trim() ?? "Group",
            Type = groupType
        };

        var pluginsEl = ElementByLocalName(groupEl, "plugins");
        if (pluginsEl != null)
        {
            var plugins = ElementsByLocalName(pluginsEl, "plugin")
                .Select(p => ParsePlugin(p, contentBase))
                .ToList();

            var order = pluginsEl.Attribute("order")?.Value;
            if (string.Equals(order, "Ascending", StringComparison.OrdinalIgnoreCase))
                plugins = plugins.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            else if (string.Equals(order, "Descending", StringComparison.OrdinalIgnoreCase))
                plugins = plugins.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

            group.Plugins.AddRange(plugins);
        }

        return group;
    }

    private static FomodPluginOption ParsePlugin(XElement pluginEl, string contentBase)
    {
        var plugin = new FomodPluginOption
        {
            Name = pluginEl.Attribute("name")?.Value?.Trim() ?? "Option",
            Description = ElementByLocalName(pluginEl, "description")?.Value?.Trim() ?? string.Empty,
            ImagePath = ResolveRelativeAsset(contentBase, ElementByLocalName(pluginEl, "image")?.Attribute("path")?.Value)
        };

        var filesEl = ElementByLocalName(pluginEl, "files");
        if (filesEl != null)
            plugin.Files.AddRange(ParseFileList(filesEl));

        var flagsEl = ElementByLocalName(pluginEl, "conditionFlags");
        if (flagsEl != null)
        {
            foreach (var flagEl in ElementsByLocalName(flagsEl, "flag"))
            {
                var name = flagEl.Attribute("name")?.Value;
                if (!string.IsNullOrWhiteSpace(name))
                    plugin.ConditionFlags.Add(new FomodFlagSetter { Name = name, Value = flagEl.Value ?? string.Empty });
            }
        }

        var tdEl = ElementByLocalName(pluginEl, "typeDescriptor");
        if (tdEl != null)
        {
            var directType = ElementByLocalName(tdEl, "type");
            if (directType != null)
            {
                plugin.DefaultType = ParsePluginType(directType.Attribute("name")?.Value);
            }
            else
            {
                var depTypeEl = ElementByLocalName(tdEl, "dependencyType");
                if (depTypeEl != null)
                {
                    var defEl = ElementByLocalName(depTypeEl, "defaultType");
                    plugin.DefaultType = ParsePluginType(defEl?.Attribute("name")?.Value);

                    var patternsEl = ElementByLocalName(depTypeEl, "patterns");
                    if (patternsEl != null)
                    {
                        foreach (var patEl in ElementsByLocalName(patternsEl, "pattern"))
                        {
                            var depEl = ElementByLocalName(patEl, "dependencies");
                            var tEl = ElementByLocalName(patEl, "type");
                            if (depEl != null && tEl != null)
                            {
                                plugin.Patterns.Add(new FomodPattern
                                {
                                    Dependencies = ParseDependencies(depEl),
                                    Type = ParsePluginType(tEl.Attribute("name")?.Value)
                                });
                            }
                        }
                    }
                }
            }
        }

        return plugin;
    }

    private static FomodCompositeDependency ParseDependencies(XElement el)
    {
        var dep = new FomodCompositeDependency
        {
            Operator = el.Attribute("operator")?.Value ?? "And"
        };

        foreach (var child in el.Elements())
        {
            switch (child.Name.LocalName.ToLowerInvariant())
            {
                case "flagdependency":
                    dep.FlagDependencies.Add(new FomodFlagDependency
                    {
                        Flag = child.Attribute("flag")?.Value ?? string.Empty,
                        Value = child.Attribute("value")?.Value ?? string.Empty
                    });
                    break;
                case "filedependency":
                    dep.FileDependencies.Add(new FomodFileDependency
                    {
                        File = child.Attribute("file")?.Value ?? string.Empty,
                        State = child.Attribute("state")?.Value ?? "Active"
                    });
                    break;
                case "dependencies":
                    dep.Nested.Add(ParseDependencies(child));
                    break;
            }
        }

        return dep;
    }

    private static List<FomodFileInstall> ParseFileList(XElement filesEl)
    {
        var list = new List<FomodFileInstall>();
        foreach (var child in filesEl.Elements())
        {
            var local = child.Name.LocalName;
            bool isFolder = local.Equals("folder", StringComparison.OrdinalIgnoreCase);
            bool isFile = local.Equals("file", StringComparison.OrdinalIgnoreCase);
            if (!isFolder && !isFile)
                continue;

            int.TryParse(child.Attribute("priority")?.Value, out int prio);
            bool.TryParse(child.Attribute("alwaysInstall")?.Value, out bool always);
            bool.TryParse(child.Attribute("installIfUsable")?.Value, out bool ifUsable);

            list.Add(new FomodFileInstall
            {
                Source = child.Attribute("source")?.Value ?? string.Empty,
                Destination = child.Attribute("destination")?.Value ?? string.Empty,
                Priority = prio,
                IsFolder = isFolder,
                AlwaysInstall = always,
                InstallIfUsable = ifUsable
            });
        }
        return list;
    }

    private static FomodPluginType ParsePluginType(string? raw) =>
        Enum.TryParse<FomodPluginType>(raw, ignoreCase: true, out var t) ? t : FomodPluginType.Optional;

    private static string? ResolveRelativeAsset(string contentBase, string? rel)
    {
        if (string.IsNullOrWhiteSpace(rel))
            return null;
        var candidate = Path.Combine(contentBase, rel.TrimStart('\\', '/').Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(candidate) ? candidate : null;
    }

    private static XElement? ElementByLocalName(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<XElement> ElementsByLocalName(XElement parent, string name) =>
        parent.Elements().Where(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
}
