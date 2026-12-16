using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Skylight.Core.Models;
using Skylight.Core.Services;
using Skylight.Mcp;
using Xunit;

namespace Skylight.Tests;

public sealed class SkylightCoreAndMcpTests : IDisposable
{
    private readonly string _tempRoot;

    public SkylightCoreAndMcpTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "SkylightTests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private AppSettings CreateTempSettings()
    {
        var gamePath = Path.Combine(_tempRoot, "SkyrimSE");
        var staging = Path.Combine(_tempRoot, "Staging");
        var downloads = Path.Combine(_tempRoot, "Downloads");
        var appLocal = Path.Combine(_tempRoot, "AppDataLocal");
        var myGames = Path.Combine(_tempRoot, "MyGames");
        var logs = Path.Combine(_tempRoot, "SkylightLogs");

        Directory.CreateDirectory(Path.Combine(gamePath, "Data"));
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(appLocal);
        Directory.CreateDirectory(myGames);
        Directory.CreateDirectory(logs);

        return new AppSettings
        {
            GamePath = gamePath,
            StagingPath = staging,
            DownloadsPath = downloads,
            AppDataLocalPath = appLocal,
            MyGamesPath = myGames,
            SkylightLogsPath = logs,
            DeploymentMethod = DeploymentMethod.Copy
        };
    }

    private static void WriteSyntheticTes4Plugin(string filePath, uint flags, string author, string description, params string[] masters)
    {
        using var subStream = new MemoryStream();
        using var subWriter = new BinaryWriter(subStream, Encoding.UTF8, leaveOpen: true);

        void WriteSubrecord(string type, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text + "\0");
            subWriter.Write(Encoding.ASCII.GetBytes(type));
            subWriter.Write((ushort)bytes.Length);
            subWriter.Write(bytes);
        }

        if (!string.IsNullOrEmpty(author)) WriteSubrecord("CNAM", author);
        if (!string.IsNullOrEmpty(description)) WriteSubrecord("SNAM", description);
        foreach (var m in masters)
            WriteSubrecord("MAST", m);

        subWriter.Flush();
        var subBytes = subStream.ToArray();

        using var fs = File.Create(filePath);
        using var writer = new BinaryWriter(fs, Encoding.UTF8);
        writer.Write(Encoding.ASCII.GetBytes("TES4"));
        writer.Write((uint)subBytes.Length);
        writer.Write(flags);
        writer.Write(new byte[12]);
        writer.Write(subBytes);
    }

    [Fact]
    public void TesPluginParser_ReadsFlagsAuthorAndMasters()
    {
        var espPath = Path.Combine(_tempRoot, "Patch.esp");
        WriteSyntheticTes4Plugin(espPath, 0x200, "SkylightAuthor", "Compatibility patch", "Skyrim.esm", "Update.esm", "CoreMod.esm");

        var parsed = TesPluginParser.ParseFile(espPath, "m1", "Patch Mod");

        Assert.Equal("Patch.esp", parsed.FileName);
        Assert.False(parsed.IsMaster);
        Assert.True(parsed.IsLight);
        Assert.Equal("ESL", parsed.TypeBadge);
        Assert.Equal("SkylightAuthor", parsed.Author);
        Assert.Equal("Compatibility patch", parsed.Description);
        Assert.Equal(new[] { "Skyrim.esm", "Update.esm", "CoreMod.esm" }, parsed.Masters);
    }

    [Fact]
    public void ConflictAnalyzer_ComputesOverrideGraphAndWinningFiles()
    {
        var modA = Path.Combine(_tempRoot, "ModA");
        var modB = Path.Combine(_tempRoot, "ModB");
        var modC = Path.Combine(_tempRoot, "ModC");
        Directory.CreateDirectory(Path.Combine(modA, "textures"));
        Directory.CreateDirectory(Path.Combine(modB, "textures"));
        Directory.CreateDirectory(Path.Combine(modB, "meshes"));
        Directory.CreateDirectory(Path.Combine(modC, "textures"));

        File.WriteAllText(Path.Combine(modA, "textures", "sky.dds"), "A");
        File.WriteAllText(Path.Combine(modA, "textures", "grass.dds"), "A");
        File.WriteAllText(Path.Combine(modB, "textures", "sky.dds"), "B");
        File.WriteAllText(Path.Combine(modB, "meshes", "sword.nif"), "B");
        File.WriteAllText(Path.Combine(modC, "textures", "sky.dds"), "C_disabled");

        var mods = new List<ModEntry>
        {
            new() { Id = "a", Name = "Texture Base", Enabled = true, Priority = 0, SourcePath = modA },
            new() { Id = "b", Name = "Sky Overhaul", Enabled = true, Priority = 1, SourcePath = modB },
            new() { Id = "c", Name = "Disabled Overhaul", Enabled = false, Priority = 2, SourcePath = modC }
        };

        var graph = ConflictAnalyzer.Analyze(mods);

        Assert.Single(graph.Conflicts);
        Assert.Equal("textures/sky.dds", graph.Conflicts[0].RelativePath);
        Assert.Equal("b", graph.Conflicts[0].WinnerModId);
        Assert.Equal(new[] { "a" }, graph.Conflicts[0].LoserModIds);

        Assert.Single(graph.Edges);
        Assert.Equal("b", graph.Edges[0].WinnerModId);
        Assert.Equal("a", graph.Edges[0].LoserModId);
        Assert.Equal(1, graph.Edges[0].FileCount);

        var winner = ConflictAnalyzer.GetFileWinner(mods, "textures/sky.dds");
        Assert.NotNull(winner);
        Assert.Equal("Sky Overhaul", winner!.WinnerModName);
    }

    [Fact]
    public void LootService_SortsBaseMastersAndYamlRules()
    {
        var settings = CreateTempSettings();
        var dataDir = settings.GameDataPath;

        WriteSyntheticTes4Plugin(Path.Combine(dataDir, "Update.esm"), 0x01, "", "");
        WriteSyntheticTes4Plugin(Path.Combine(dataDir, "Skyrim.esm"), 0x01, "", "");

        var mod1Dir = Path.Combine(settings.StagingPath, "Mod1");
        var mod2Dir = Path.Combine(settings.StagingPath, "Mod2");
        Directory.CreateDirectory(mod1Dir);
        Directory.CreateDirectory(mod2Dir);

        WriteSyntheticTes4Plugin(Path.Combine(mod1Dir, "FirstMod.esp"), 0, "", "", "Skyrim.esm");
        WriteSyntheticTes4Plugin(Path.Combine(mod2Dir, "PatchForFirst.esp"), 0, "", "", "Skyrim.esm", "FirstMod.esp");

        var masterlistPath = Path.Combine(_tempRoot, "masterlist.yaml");
        File.WriteAllText(masterlistPath, """
            plugins:
              - name: 'LateEsp.esp'
                after:
                  - 'PatchForFirst.esp'
            """);

        var mod3Dir = Path.Combine(settings.StagingPath, "Mod3");
        Directory.CreateDirectory(mod3Dir);
        WriteSyntheticTes4Plugin(Path.Combine(mod3Dir, "LateEsp.esp"), 0, "", "", "Skyrim.esm");

        var mods = new List<ModEntry>
        {
            new() { Id = "m2", Name = "Mod2", Enabled = true, Priority = 0, SourcePath = mod2Dir },
            new() { Id = "m3", Name = "Mod3", Enabled = true, Priority = 1, SourcePath = mod3Dir },
            new() { Id = "m1", Name = "Mod1", Enabled = true, Priority = 2, SourcePath = mod1Dir }
        };

        var loot = new LootService();
        var discovered = loot.DiscoverPlugins(settings, mods);
        var sorted = loot.SortPlugins(discovered, masterlistPath: masterlistPath);

        var names = sorted.SortedPlugins.Select(p => p.FileName).ToList();
        Assert.True(names.IndexOf("Skyrim.esm") < names.IndexOf("Update.esm"));
        Assert.True(names.IndexOf("Update.esm") < names.IndexOf("FirstMod.esp"));
        Assert.True(names.IndexOf("FirstMod.esp") < names.IndexOf("PatchForFirst.esp"));
        Assert.True(names.IndexOf("PatchForFirst.esp") < names.IndexOf("LateEsp.esp"));
    }

    [Fact]
    public async Task DeploymentService_DeploysWinnersAndPurgesCleanlyPreservingVanilla()
    {
        var settings = CreateTempSettings();
        var vanillaFile = Path.Combine(settings.GameDataPath, "Skyrim.esm");
        await File.WriteAllTextAsync(vanillaFile, "VANILLA");

        var mod1 = Path.Combine(settings.StagingPath, "Mod1");
        var mod2 = Path.Combine(settings.StagingPath, "Mod2");
        Directory.CreateDirectory(Path.Combine(mod1, "scripts"));
        Directory.CreateDirectory(Path.Combine(mod2, "scripts"));
        await File.WriteAllTextAsync(Path.Combine(mod1, "scripts", "test.pex"), "FROM_MOD1");
        await File.WriteAllTextAsync(Path.Combine(mod2, "scripts", "test.pex"), "FROM_MOD2");
        WriteSyntheticTes4Plugin(Path.Combine(mod2, "CoolMod.esp"), 0, "Author", "");

        var mods = new List<ModEntry>
        {
            new() { Id = "1", Name = "Mod1", Enabled = true, Priority = 0, SourcePath = mod1 },
            new() { Id = "2", Name = "Mod2", Enabled = true, Priority = 1, SourcePath = mod2 }
        };

        var loot = new LootService();
        var plugins = loot.DiscoverPlugins(settings, mods);
        var deployer = new DeploymentService();

        var res = await deployer.DeployAsync(settings, mods, plugins);
        Assert.Equal(2, res.DeployedFiles);
        Assert.Equal("FROM_MOD2", await File.ReadAllTextAsync(Path.Combine(settings.GameDataPath, "scripts", "test.pex")));
        Assert.Contains("*CoolMod.esp", await File.ReadAllTextAsync(Path.Combine(settings.AppDataLocalPath, "plugins.txt")));

        int purged = await deployer.PurgeAsync(settings);
        Assert.Equal(2, purged);
        Assert.False(File.Exists(Path.Combine(settings.GameDataPath, "scripts", "test.pex")));
        Assert.True(File.Exists(vanillaFile));
    }

    [Fact]
    public async Task JsonAndVortexImporters_RoundTripAndImportVortexFormats()
    {
        var settings = CreateTempSettings();
        var vortexStaging = Path.Combine(_tempRoot, "VortexStaging");
        var modFolder = Path.Combine(vortexStaging, "SkyUI_5_2");
        Directory.CreateDirectory(modFolder);
        await File.WriteAllTextAsync(Path.Combine(modFolder, "SkyUI_SE.esp"), "fake");

        // 1. Vortex state backup JSON
        var backupPath = Path.Combine(_tempRoot, "vortex_backup.json");
        await File.WriteAllTextAsync(backupPath, $$"""
            {
              "settings": {
                "mods": {
                  "installPath": {
                    "skyrimse": "{{vortexStaging.Replace("\\", "\\\\")}}"
                  }
                }
              },
              "persistent": {
                "profiles": {
                  "p1": {
                    "gameId": "skyrimse",
                    "modState": {
                      "SkyUI_5_2": { "enabled": true }
                    }
                  }
                },
                "mods": {
                  "skyrimse": {
                    "SkyUI_5_2": {
                      "installationPath": "SkyUI_5_2",
                      "attributes": {
                        "modName": "SkyUI SE",
                        "version": "5.2SE",
                        "author": "schlangster",
                        "modId": 12604
                      }
                    }
                  }
                },
                "loadOrder": {
                  "SkyUI_SE.esp": { "enabled": true, "loadOrder": 0 }
                }
              }
            }
            """);

        var workspace = new SkylightWorkspaceState { Settings = settings };
        var vortexRes = await VortexImporter.ImportIntoWorkspaceAsync(backupPath, workspace, copyToSkylightStaging: true);

        Assert.Single(vortexRes.Mods);
        Assert.Equal("SkyUI SE", workspace.Mods[0].Name);
        Assert.Equal(12604, workspace.Mods[0].NexusModId);
        Assert.StartsWith(settings.StagingPath, workspace.Mods[0].SourcePath, StringComparison.OrdinalIgnoreCase);
        Assert.Single(workspace.PluginOrder);

        // 2. JSON export & import round-trip
        var json = JsonProfileService.ExportProfileToJson(workspace);
        var parsedProfile = JsonProfileService.ImportProfileFromJson(json);
        var restored = new SkylightWorkspaceState { Settings = settings };
        var (importedMods, importedPlugins, _) = JsonProfileService.ApplyImportedProfile(restored, parsedProfile, replaceExisting: true);

        Assert.Equal(1, importedMods);
        Assert.Equal(1, importedPlugins);
        Assert.Equal("SkyUI SE", restored.Mods[0].Name);

        // 3. Deployment manifest import
        var manifestPath = Path.Combine(settings.GameDataPath, "vortex.deployment.json");
        await File.WriteAllTextAsync(manifestPath, $$"""
            {
              "instance": "123",
              "files": [
                { "relPath": "SkyUI_SE.esp", "source": "{{modFolder.Replace("\\", "\\\\")}}", "target": "SkyUI_SE.esp" }
              ]
            }
            """);
        var manifestPreview = await VortexImporter.PreviewAsync(manifestPath, settings);
        Assert.Single(manifestPreview.Mods);
        Assert.Equal("SkyUI_5_2", manifestPreview.Mods[0].Name);
    }

    [Fact]
    public void ArchiveInstaller_ExtractsZipAndNormalizesDataRoot()
    {
        var zipPath = Path.Combine(_tempRoot, "CoolMod.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry1 = zip.CreateEntry("CoolMod-1.0/Data/textures/armor.dds");
            using (var w = new StreamWriter(entry1.Open())) w.Write("DDS");

            var infoEntry = zip.CreateEntry("CoolMod-1.0/fomod/info.xml");
            using (var w = new StreamWriter(infoEntry.Open()))
                w.Write("<fomod><Name>Cool Armor</Name><Author>Modder</Author><Version>2.1</Version></fomod>");
        }

        var staging = Path.Combine(_tempRoot, "StagingOut");
        var installed = ArchiveInstaller.InstallArchive(zipPath, staging, nextPriority: 0);

        Assert.Equal("Cool Armor", installed.Name);
        Assert.Equal("Modder", installed.Author);
        Assert.Equal("2.1", installed.Version);
        Assert.True(File.Exists(Path.Combine(installed.SourcePath, "textures", "armor.dds")));
    }

    [Fact]
    public void LogServiceAndNexusParser_DiscoverLogsAndParseNxm()
    {
        var settings = CreateTempSettings();
        var skseDir = Path.Combine(settings.MyGamesPath, "SKSE");
        Directory.CreateDirectory(skseDir);
        var crashLog = Path.Combine(skseDir, "crash-2026-12-14.log");
        File.WriteAllLines(crashLog, new[]
        {
            "SKSE64 runtime initializing",
            "WARNING: plugin mismatch",
            "Unhandled native exception occurred at 0x7FF7"
        });

        var svc = new LogService();
        var logs = svc.DiscoverLogs(settings);
        Assert.Single(logs);
        Assert.Equal("Crash", logs[0].Category);
        Assert.Equal(1, logs[0].ErrorCount);
        Assert.Equal(1, logs[0].WarningCount);

        var errorsOnly = svc.ReadLog(crashLog, severityFilter: "Error");
        Assert.Single(errorsOnly);

        var nxm = NexusModsClient.ParseNxmUri("nxm://skyrimspecialedition/mods/12604/files/35407?key=abc&expires=999999");
        Assert.NotNull(nxm);
        Assert.Equal("skyrimspecialedition", nxm!.GameDomain);
        Assert.Equal(12604, nxm.ModId);
        Assert.Equal(35407, nxm.FileId);
        Assert.Equal("abc", nxm.Key);
    }

    [Fact]
    public async Task McpServer_HandlesInitializeToolsAndResources()
    {
        var settings = CreateTempSettings();
        var modA = Path.Combine(settings.StagingPath, "Base");
        var modB = Path.Combine(settings.StagingPath, "Override");
        Directory.CreateDirectory(modA);
        Directory.CreateDirectory(modB);
        await File.WriteAllTextAsync(Path.Combine(modA, "mesh.nif"), "A");
        await File.WriteAllTextAsync(Path.Combine(modB, "mesh.nif"), "B");

        var statePath = Path.Combine(_tempRoot, "state.json");
        var state = new SkylightWorkspaceState
        {
            Settings = settings,
            Mods = new List<ModEntry>
            {
                new() { Id = "m1", Name = "Base", Enabled = true, Priority = 0, SourcePath = modA },
                new() { Id = "m2", Name = "Override", Enabled = true, Priority = 1, SourcePath = modB }
            }
        };
        await JsonProfileService.SaveWorkspaceAsync(state, statePath);

        var input = new StringReader(string.Join('\n', new[]
        {
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized","params":{}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_file_winner","arguments":{"relativePath":"mesh.nif"}}}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"analyze_conflicts","arguments":{}}}""",
            """{"jsonrpc":"2.0","id":5,"method":"resources/read","params":{"uri":"skylight://mods"}}"""
        }));
        var output = new StringWriter();

        var server = new McpServer(statePath);
        await server.RunAsync(input, output);

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length); // notification produces no response

        var initResp = JsonNode.Parse(lines[0])!;
        Assert.Equal("skylight-mod-manager", initResp["result"]?["serverInfo"]?["name"]?.GetValue<string>());

        var toolsResp = JsonNode.Parse(lines[1])!;
        var tools = toolsResp["result"]?["tools"]?.AsArray();
        Assert.NotNull(tools);
        Assert.True(tools!.Count >= 15);

        var winnerResp = JsonNode.Parse(lines[2])!;
        var winnerText = winnerResp["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        Assert.Contains("Override", winnerText);

        var resResp = JsonNode.Parse(lines[4])!;
        var resText = resResp["result"]?["contents"]?[0]?["text"]?.GetValue<string>();
        Assert.Contains("Base", resText);
    }

    private string CreateSampleFomodArchive(string fileName = "FancyMod_FOMOD.zip")
    {
        var zipPath = Path.Combine(_tempRoot, fileName);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        void AddEntry(string path, string content)
        {
            var e = zip.CreateEntry(path);
            using var w = new StreamWriter(e.Open());
            w.Write(content);
        }

        AddEntry("fomod/info.xml", "<fomod><Name>Fancy Overhaul</Name><Author>TestAuthor</Author><Version>3.2.0</Version></fomod>");
        AddEntry("fomod/ModuleConfig.xml", """
            <config xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <moduleName>Fancy Overhaul</moduleName>
              <requiredInstallFiles>
                <folder source="00_Core" destination="" priority="0" />
              </requiredInstallFiles>
              <installSteps order="Explicit">
                <installStep name="Texture Quality">
                  <optionalFileGroups order="Explicit">
                    <group name="Resolution" type="SelectExactlyOne">
                      <plugins order="Explicit">
                        <plugin name="2K Textures">
                          <description>Balanced 2K resolution.</description>
                          <files>
                            <folder source="01_2K" destination="" priority="1" />
                          </files>
                          <conditionFlags>
                            <flag name="tex_mode">2k</flag>
                          </conditionFlags>
                          <typeDescriptor>
                            <type name="Recommended" />
                          </typeDescriptor>
                        </plugin>
                        <plugin name="4K Textures">
                          <description>Ultra 4K resolution.</description>
                          <files>
                            <folder source="02_4K" destination="" priority="1" />
                          </files>
                          <conditionFlags>
                            <flag name="tex_mode">4k</flag>
                          </conditionFlags>
                          <typeDescriptor>
                            <type name="Optional" />
                          </typeDescriptor>
                        </plugin>
                      </plugins>
                    </group>
                  </optionalFileGroups>
                </installStep>
                <installStep name="Patches">
                  <optionalFileGroups order="Explicit">
                    <group name="Compatibility" type="SelectAny">
                      <plugins order="Explicit">
                        <plugin name="USSEP Patch">
                          <description>Patch for Unofficial Skyrim Special Edition Patch.</description>
                          <files>
                            <file source="03_Patches/Fancy_USSEP.esp" destination="Fancy_USSEP.esp" priority="2" />
                          </files>
                          <typeDescriptor>
                            <dependencyType>
                              <defaultType name="NotUsable" />
                              <patterns>
                                <pattern>
                                  <dependencies operator="And">
                                    <fileDependency file="USSEP.esp" state="Active" />
                                  </dependencies>
                                  <type name="Recommended" />
                                </pattern>
                              </patterns>
                            </dependencyType>
                          </typeDescriptor>
                        </plugin>
                      </plugins>
                    </group>
                  </optionalFileGroups>
                </installStep>
              </installSteps>
              <conditionalFileInstalls>
                <patterns>
                  <pattern>
                    <dependencies operator="And">
                      <flagDependency flag="tex_mode" value="4k" />
                    </dependencies>
                    <files>
                      <file source="04_Extras/4k_gloss.dds" destination="textures/4k_gloss.dds" priority="5" />
                    </files>
                  </pattern>
                </patterns>
              </conditionalFileInstalls>
            </config>
            """);

        AddEntry("00_Core/Fancy.esp", "CORE_ESP");
        AddEntry("01_2K/textures/rock.dds", "ROCK_2K");
        AddEntry("02_4K/textures/rock.dds", "ROCK_4K");
        AddEntry("03_Patches/Fancy_USSEP.esp", "USSEP_PATCH");
        AddEntry("04_Extras/4k_gloss.dds", "GLOSS_4K");
        return zipPath;
    }

    [Fact]
    public void FomodService_ParsesModuleConfigEvaluatesConditionsAndInstallsSelectedOptions()
    {
        var settings = CreateTempSettings();
        var zipPath = CreateSampleFomodArchive();

        // Scenario A: USSEP.esp active + Recommended defaults (2K + USSEP Patch, no 4K gloss)
        var envWithUssep = new FomodEnvironmentContext(settings, new[]
        {
            new PluginEntry { FileName = "USSEP.esp", Enabled = true }
        });

        using var prepared = ArchiveInstaller.PrepareArchive(zipPath, settings.StagingPath);
        Assert.NotNull(prepared.FomodPackage);
        Assert.Equal("Fancy Overhaul", prepared.FomodPackage!.ModuleName);
        Assert.Equal(2, prepared.FomodPackage.Steps.Count);

        var recMod = ArchiveInstaller.CommitPreparedInstall(prepared, settings.StagingPath, 0, fomodEnv: envWithUssep);
        Assert.Equal("FOMOD", recMod.Category);
        Assert.Equal("3.2.0", recMod.Version);
        Assert.Equal("ROCK_2K", File.ReadAllText(Path.Combine(recMod.SourcePath, "textures", "rock.dds")));
        Assert.True(File.Exists(Path.Combine(recMod.SourcePath, "Fancy.esp")));
        Assert.True(File.Exists(Path.Combine(recMod.SourcePath, "Fancy_USSEP.esp")));
        Assert.False(File.Exists(Path.Combine(recMod.SourcePath, "textures", "4k_gloss.dds")));

        // Scenario B: User selects 4K Textures explicitly -> conditionalFileInstalls 4k_gloss.dds installs too
        var opt4k = prepared.FomodPackage.Steps[0].Groups[0].Plugins.First(p => p.Name == "4K Textures");
        var customSelections = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { opt4k.Id };
        var customMod = ArchiveInstaller.CommitPreparedInstall(prepared, settings.StagingPath, 1, customSelections, envWithUssep);

        Assert.Equal("ROCK_4K", File.ReadAllText(Path.Combine(customMod.SourcePath, "textures", "rock.dds")));
        Assert.True(File.Exists(Path.Combine(customMod.SourcePath, "textures", "4k_gloss.dds")));
        Assert.False(File.Exists(Path.Combine(customMod.SourcePath, "Fancy_USSEP.esp")));
    }

    [Fact]
    public async Task McpServer_InspectsAndInstallsFomodArchiveWithCustomSelections()
    {
        var settings = CreateTempSettings();
        var zipPath = CreateSampleFomodArchive("McpFomod.zip");
        var statePath = Path.Combine(_tempRoot, "fomod_state.json");
        await JsonProfileService.SaveWorkspaceAsync(new SkylightWorkspaceState { Settings = settings }, statePath);

        var inspectReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "inspect_fomod_archive",
                ["arguments"] = new JsonObject { ["archivePath"] = zipPath }
            }
        }.ToJsonString();

        var installReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "install_mod_archive",
                ["arguments"] = new JsonObject
                {
                    ["archivePath"] = zipPath,
                    ["fomodSelections"] = new JsonArray("4K Textures")
                }
            }
        }.ToJsonString();

        var output = new StringWriter();
        var server = new McpServer(statePath);
        await server.RunAsync(new StringReader(inspectReq + "\n" + installReq), output);

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);

        var inspectText = JsonNode.Parse(lines[0])!["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        Assert.Contains("Texture Quality", inspectText);
        Assert.Contains("4K Textures", inspectText);

        var reloaded = await JsonProfileService.LoadWorkspaceAsync(statePath);
        Assert.Single(reloaded.Mods);
        Assert.Equal("ROCK_4K", await File.ReadAllTextAsync(Path.Combine(reloaded.Mods[0].SourcePath, "textures", "rock.dds")));
        Assert.True(File.Exists(Path.Combine(reloaded.Mods[0].SourcePath, "textures", "4k_gloss.dds")));
    }

    [Fact]
    public async Task AsyncIoServices_AndConfigurableLaunchTargets_WorkNonBlocking()
    {
        var settings = CreateTempSettings();
        await File.WriteAllTextAsync(Path.Combine(settings.GamePath, "skse64_loader.exe"), "SKSE");
        await File.WriteAllTextAsync(Path.Combine(settings.GamePath, "SkyrimSE.exe"), "SKYRIM");
        settings.LaunchTargets = PathDetector.DetectDefaultLaunchTargets(settings);
        settings.LaunchTargets.Add(new LaunchTarget
        {
            Name = "SSEEdit",
            ExecutablePath = Path.Combine(_tempRoot, "SSEEdit.exe"),
            Arguments = "-quickautoclean",
            ShowInQuickLaunch = true
        });

        var statePath = Path.Combine(_tempRoot, "async_state.json");
        var state = new SkylightWorkspaceState { Settings = settings };
        await JsonProfileService.SaveWorkspaceAsync(state, statePath);
        var loaded = await JsonProfileService.LoadWorkspaceAsync(statePath);

        Assert.Contains(loaded.Settings.LaunchTargets, t => t.Name == "SKSE64" && t.IsPrimary);
        Assert.Contains(loaded.Settings.LaunchTargets, t => t.Name == "SSEEdit" && t.Arguments == "-quickautoclean");

        // Verify async log read & async conflict analysis & async deploy progress reporting
        var skseDir = Path.Combine(settings.MyGamesPath, "SKSE");
        Directory.CreateDirectory(skseDir);
        var logFile = Path.Combine(skseDir, "skse64.log");
        await File.WriteAllLinesAsync(logFile, new[] { "SKSE64 loaded", "ERROR: test issue" });

        var logSvc = new LogService();
        var logs = await logSvc.DiscoverLogsAsync(settings);
        Assert.Single(logs);
        var errLines = await logSvc.ReadLogAsync(logFile, severityFilter: "Error");
        Assert.Single(errLines);

        var modDir = Path.Combine(settings.StagingPath, "AsyncMod");
        Directory.CreateDirectory(modDir);
        await File.WriteAllTextAsync(Path.Combine(modDir, "test.txt"), "data");
        var mods = new List<ModEntry> { new() { Id = "1", Name = "AsyncMod", Enabled = true, Priority = 0, SourcePath = modDir } };

        var graph = await ConflictAnalyzer.AnalyzeAsync(mods);
        Assert.Single(graph.Nodes);

        var progressReports = new List<DeploymentProgress>();
        var progress = new Progress<DeploymentProgress>(p => progressReports.Add(p));
        var deployer = new DeploymentService();
        var deployRes = await deployer.DeployAsync(settings, mods, Array.Empty<PluginEntry>(), progress: progress);
        Assert.Equal(1, deployRes.DeployedFiles);
    }

    [Fact]
    public async Task DeploymentService_DisablingVortexImportedModRemovesLegacyVortexAndStaleFiles()
    {
        var settings = CreateTempSettings();
        var vanillaFile = Path.Combine(settings.GameDataPath, "Skyrim.esm");
        await File.WriteAllTextAsync(vanillaFile, "VANILLA");

        // Simulate Vortex staging + leftover Vortex deployment in Data
        var vortexModDir = Path.Combine(_tempRoot, "VortexMods", "StopOnSlash");
        Directory.CreateDirectory(Path.Combine(vortexModDir, "SKSE", "Plugins"));
        var dllContent = "STOP_ON_SLASH_DLL_BYTES";
        await File.WriteAllTextAsync(Path.Combine(vortexModDir, "SKSE", "Plugins", "StopOnSlash.dll"), dllContent);

        var deployedDataDll = Path.Combine(settings.GameDataPath, "SKSE", "Plugins", "StopOnSlash.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(deployedDataDll)!);
        await File.WriteAllTextAsync(deployedDataDll, dllContent);
        await File.WriteAllTextAsync(deployedDataDll + ".skylight_backup", dllContent);

        await File.WriteAllTextAsync(Path.Combine(settings.GameDataPath, "vortex.deployment.json"), """
            {
              "instance": "vortex",
              "files": [
                { "relPath": "SKSE\\Plugins\\StopOnSlash.dll", "source": "StopOnSlash", "target": "" }
              ]
            }
            """);

        var mods = new List<ModEntry>
        {
            new() { Id = "sos", Name = "StopOnSlash", Enabled = false, Priority = 0, SourcePath = vortexModDir }
        };

        var deployer = new DeploymentService();
        var res = await deployer.DeployAsync(settings, mods, Array.Empty<PluginEntry>());

        Assert.Equal(0, res.DeployedFiles);
        Assert.False(File.Exists(deployedDataDll));
        Assert.False(File.Exists(deployedDataDll + ".skylight_backup"));
        Assert.False(File.Exists(Path.Combine(settings.GameDataPath, "vortex.deployment.json")));
        Assert.True(File.Exists(vanillaFile));

        // Also test disabled mod cleanup even when vortex.deployment.json is already absent
        Directory.CreateDirectory(Path.GetDirectoryName(deployedDataDll)!);
        await File.WriteAllTextAsync(deployedDataDll, dllContent);
        await deployer.DeployAsync(settings, mods, Array.Empty<PluginEntry>());
        Assert.False(File.Exists(deployedDataDll));
    }

    [Fact]
    public async Task DeploymentService_DifferentialParallelDeploySkipsUnchangedFilesAndUpdatesChanged()
    {
        var settings = CreateTempSettings();
        var mod1 = Path.Combine(settings.StagingPath, "Mod1");
        var mod2 = Path.Combine(settings.StagingPath, "Mod2");
        Directory.CreateDirectory(Path.Combine(mod1, "textures"));
        Directory.CreateDirectory(Path.Combine(mod2, "textures"));

        await File.WriteAllTextAsync(Path.Combine(mod1, "textures", "keep.dds"), "KEEP_V1");
        await File.WriteAllTextAsync(Path.Combine(mod1, "textures", "swap.dds"), "FROM_MOD1");
        await File.WriteAllTextAsync(Path.Combine(mod2, "textures", "swap.dds"), "FROM_MOD2");

        var m1 = new ModEntry { Id = "1", Name = "Mod1", Enabled = true, Priority = 0, SourcePath = mod1 };
        var m2 = new ModEntry { Id = "2", Name = "Mod2", Enabled = false, Priority = 1, SourcePath = mod2 };
        var mods = new List<ModEntry> { m1, m2 };

        var deployer = new DeploymentService();

        // First deploy: 2 files deployed
        var first = await deployer.DeployAsync(settings, mods, Array.Empty<PluginEntry>());
        Assert.Equal(2, first.DeployedFiles);
        Assert.Equal(0, first.UnchangedFiles);

        var keepTarget = Path.Combine(settings.GameDataPath, "textures", "keep.dds");
        var swapTarget = Path.Combine(settings.GameDataPath, "textures", "swap.dds");
        var sentinelTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(keepTarget, sentinelTime);

        // Second deploy with Mod2 enabled: keep.dds must remain untouched, swap.dds updated
        m2.Enabled = true;
        var second = await deployer.DeployAsync(settings, mods, Array.Empty<PluginEntry>());
        Assert.Equal(1, second.UnchangedFiles);
        Assert.Equal(1, second.DeployedFiles);
        Assert.Equal(sentinelTime, File.GetLastWriteTimeUtc(keepTarget));
        Assert.Equal("FROM_MOD2", await File.ReadAllTextAsync(swapTarget));

        // Third deploy with no changes: 2 unchanged, 0 deployed
        var third = await deployer.DeployAsync(settings, mods, Array.Empty<PluginEntry>());
        Assert.Equal(2, third.UnchangedFiles);
        Assert.Equal(0, third.DeployedFiles);
    }

    [Fact]
    public async Task GitCheckpointService_TracksConfigOnlyComputesHumanDiffAndRevertsSafely()
    {
        if (!await GitCheckpointService.IsGitAvailableAsync())
            return;

        var settings = CreateTempSettings();
        settings.ConfigHistoryPath = Path.Combine(_tempRoot, "config-history");
        settings.NexusApiKey = "SECRET_SHOULD_NOT_BE_COMMITTED";

        var modA = new ModEntry { Id = "a", Name = "ModA", Enabled = true, Priority = 0, Category = "Textures & Meshes", ColorHex = "#10B981" };
        var modB = new ModEntry { Id = "b", Name = "ModB", Enabled = false, Priority = 1, Category = "General", ColorHex = "#94A3B8" };

        var workspace = new SkylightWorkspaceState
        {
            Settings = settings,
            Mods = new List<ModEntry> { modA, modB }
        };
        var plugins = new List<PluginEntry>
        {
            new() { FileName = "Skyrim.esm", Enabled = true, LoadOrder = 0 },
            new() { FileName = "ModA.esp", Enabled = true, LoadOrder = 1 }
        };

        var git = new GitCheckpointService();
        var cp1 = await git.CreateCheckpointAsync(workspace, plugins, "Baseline config", allowEmpty: true);
        Assert.NotNull(cp1);

        // Verify secrets omitted & gitignore excludes binaries
        var committedSettings = await File.ReadAllTextAsync(Path.Combine(settings.ConfigHistoryPath, "settings.json"));
        Assert.DoesNotContain("SECRET_SHOULD_NOT_BE_COMMITTED", committedSettings);
        Assert.Contains("*.dds", await File.ReadAllTextAsync(Path.Combine(settings.ConfigHistoryPath, ".gitignore")));

        // Modify config
        modA.Enabled = false;
        modA.Priority = 1;
        modB.Enabled = true;
        modB.Priority = 0;
        modB.Category = "Gameplay & Combat";
        modB.ColorHex = "#EF4444";

        var cp2 = await git.CreateCheckpointAsync(workspace, plugins, "Deploy: swapped priorities");
        Assert.NotNull(cp2);

        var diff = await git.GetCheckpointDiffAsync(settings, cp2!.CommitHash);
        Assert.Contains(diff.SummaryChanges, s => s.Contains("Disabled mod: ModA"));
        Assert.Contains(diff.SummaryChanges, s => s.Contains("Enabled mod: ModB"));
        Assert.Contains(diff.SummaryChanges, s => s.Contains("Priority changed: ModA"));

        // Revert back to cp1
        var revertCp = await git.RevertToCheckpointAsync(workspace, cp1!.CommitHash, plugins);
        Assert.NotNull(revertCp);
        Assert.StartsWith("Revert to", revertCp!.Message);
        Assert.True(workspace.Mods.First(m => m.Id == "a").Enabled);
        Assert.False(workspace.Mods.First(m => m.Id == "b").Enabled);
        Assert.Equal("Textures & Meshes", workspace.Mods.First(m => m.Id == "a").Category);
        Assert.Equal("#10B981", workspace.Mods.First(m => m.Id == "a").ColorHex);

        var history = await git.GetCheckpointsAsync(settings);
        Assert.Equal(3, history.Count);
    }

    [Fact]
    public async Task McpServer_ManagesCategoriesAndGitCheckpoints()
    {
        if (!await GitCheckpointService.IsGitAvailableAsync())
            return;

        var settings = CreateTempSettings();
        settings.ConfigHistoryPath = Path.Combine(_tempRoot, "mcp-git-history");
        var statePath = Path.Combine(_tempRoot, "mcp_cat_state.json");
        var state = new SkylightWorkspaceState
        {
            Settings = settings,
            Mods = new List<ModEntry>
            {
                new() { Id = "m1", Name = "SkyUI", Enabled = true, Priority = 0, Category = "General" }
            }
        };
        await JsonProfileService.SaveWorkspaceAsync(state, statePath);

        string Call(int id, string name, JsonObject args) => new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = name, ["arguments"] = args }
        }.ToJsonString();

        var input = new StringReader(string.Join('\n', new[]
        {
            Call(1, "set_mod_category", new JsonObject { ["mod"] = "SkyUI", ["category"] = "UI & HUD", ["colorHex"] = "#06B6D4" }),
            Call(2, "create_config_checkpoint", new JsonObject { ["message"] = "Tagged SkyUI" }),
            Call(3, "list_config_checkpoints", new JsonObject())
        }));
        var output = new StringWriter();

        var server = new McpServer(statePath);
        await server.RunAsync(input, output);

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);

        var listText = JsonNode.Parse(lines[2])!["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        Assert.Contains("Tagged SkyUI", listText);

        var reloaded = await JsonProfileService.LoadWorkspaceAsync(statePath);
        Assert.Equal("UI & HUD", reloaded.Mods[0].Category);
        Assert.Equal("#06B6D4", reloaded.Mods[0].ColorHex);
    }

    [Fact]
    public async Task SystemOptimization_ReadsHardwareUpdatesIniAndParsesGraphQlSearch()
    {
        var settings = CreateTempSettings();
        var prefsPath = Path.Combine(settings.MyGamesPath, "SkyrimPrefs.ini");
        await File.WriteAllTextAsync(prefsPath, """
            ; User prefs
            [Display]
            iSize W=1920
            iSize H=1080
            [TerrainManager]
            fTreeLoadDistance=75000
            """);

        await SystemOptimizationService.UpdateSkyrimIniSettingAsync(settings, "SkyrimPrefs.ini", "Display", "iShadowMapResolution", "2048");
        await SystemOptimizationService.UpdateSkyrimIniSettingAsync(settings, "SkyrimPrefs.ini", "Display", "iSize W", "2560");
        await SystemOptimizationService.UpdateSkyrimIniSettingAsync(settings, "SkyrimPrefs.ini", "Particles", "iMaxDesired", "750");

        var parsed = SystemOptimizationService.ReadSkyrimIniFiles(settings);
        Assert.Equal("2560", parsed["SkyrimPrefs.ini"]["Display"]["iSize W"]);
        Assert.Equal("2048", parsed["SkyrimPrefs.ini"]["Display"]["iShadowMapResolution"]);
        Assert.Equal("750", parsed["SkyrimPrefs.ini"]["Particles"]["iMaxDesired"]);

        var hw = await SystemOptimizationService.GetHardwareInfoAsync(settings);
        Assert.True(hw.LogicalCores > 0);

        // Verify GraphQL response parsing with stub HttpClient
        var handler = new StubHttpHandler("""
            {
              "data": {
                "mods": {
                  "nodes": [
                    { "modId": 17230, "name": "SSE Engine Fixes", "summary": "SKSE64 plugin", "version": "6.2", "author": "aers", "endorsements": 120000 }
                  ],
                  "totalCount": 1
                }
              }
            }
            """);
        using var http = new HttpClient(handler);
        using var nexus = new NexusModsClient(http);
        var (mods, total) = await nexus.SearchModsAsync("Engine Fixes");
        Assert.Equal(1, total);
        Assert.Single(mods);
        Assert.Equal(17230, mods[0].ModId);
        Assert.Equal("SSE Engine Fixes", mods[0].Name);
    }

    [Fact]
    public async Task McpServer_QueuesDownloadsAndUpdatesSkyrimIni()
    {
        var settings = CreateTempSettings();
        var statePath = Path.Combine(_tempRoot, "queue_state.json");
        await JsonProfileService.SaveWorkspaceAsync(new SkylightWorkspaceState { Settings = settings }, statePath);

        string Call(int id, string name, JsonObject args) => new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = name, ["arguments"] = args }
        }.ToJsonString();

        var queueReq = Call(1, "queue_nexus_downloads", new JsonObject
        {
            ["items"] = new JsonArray
            {
                new JsonObject
                {
                    ["modId"] = 17230,
                    ["fileId"] = 489502,
                    ["modName"] = "SSE Engine Fixes",
                    ["category"] = "Bug Fixes & Core",
                    ["colorHex"] = "#3B82F6",
                    ["fomodSelections"] = new JsonArray("Part 1")
                }
            }
        });
        var iniReq = Call(2, "update_skyrim_ini", new JsonObject
        {
            ["fileName"] = "Skyrim.ini",
            ["section"] = "General",
            ["key"] = "bBorderRegionsEnabled",
            ["value"] = "0"
        });
        var listReq = Call(3, "list_download_queue", new JsonObject());

        var output = new StringWriter();
        var server = new McpServer(statePath);
        await server.RunAsync(new StringReader(string.Join('\n', queueReq, iniReq, listReq)), output);

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Contains("SSE Engine Fixes", JsonNode.Parse(lines[2])!["result"]?["content"]?[0]?["text"]?.GetValue<string>());

        var reloaded = await JsonProfileService.LoadWorkspaceAsync(statePath);
        Assert.Single(reloaded.DownloadQueue);
        Assert.Equal("Pending", reloaded.DownloadQueue[0].Status);
        Assert.Equal("Part 1", reloaded.DownloadQueue[0].FomodSelections[0]);

        var ini = SystemOptimizationService.ReadSkyrimIniFiles(settings);
        Assert.Equal("0", ini["Skyrim.ini"]["General"]["bBorderRegionsEnabled"]);
    }

    [Fact]
    public async Task StartupDiagnostics_RecordsDialogsAndParsesSksePluginFailures()
    {
        var settings = CreateTempSettings();
        var skseDir = Path.Combine(settings.MyGamesPath, "SKSE");
        Directory.CreateDirectory(skseDir);
        await File.WriteAllLinesAsync(Path.Combine(skseDir, "skse64.log"), new[]
        {
            "SKSE64 runtime: initialize (version = 2.3.1 01070680)",
            "checking plugin Weightless.dll",
            "checking plugin PayloadInterpreter.dll",
            "plugin PayloadInterpreter.dll (00000001 PayloadInterpreter 01000000) must be recompiled for new address library 0 (handle 0)",
            "plugin Weightless.dll (00000001 Weightless 01040000) loaded correctly (handle 1)"
        });

        await StartupDiagnosticsService.RecordDialogAsync(settings, new StartupDialogRecord
        {
            ProcessName = "skse64_loader",
            ProcessId = 1234,
            Title = "SKSE Plugin Loader",
            Message = "A DLL plugin has failed to load correctly: PayloadInterpreter.dll"
        });

        var statePath = Path.Combine(_tempRoot, "diag_state.json");
        await JsonProfileService.SaveWorkspaceAsync(new SkylightWorkspaceState { Settings = settings }, statePath);

        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "get_startup_dialogs",
                ["arguments"] = new JsonObject()
            }
        }.ToJsonString();

        var output = new StringWriter();
        var server = new McpServer(statePath);
        await server.RunAsync(new StringReader(req), output);

        var text = JsonNode.Parse(output.ToString().Trim())!["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        Assert.Contains("PayloadInterpreter.dll", text);
        Assert.Contains("must be recompiled for new address library", text);
        Assert.Contains("Weightless.dll", text);
    }

    [Fact]
    public async Task Profiles_IsolateModStatesAndPerProfileThemesAsync()
    {
        var settings = CreateTempSettings();
        settings.Theme = "Midnight";

        var state = new SkylightWorkspaceState
        {
            ActiveProfileName = "Default",
            Settings = settings,
            Mods = new List<ModEntry>
            {
                new() { Id = "m1", Name = "Mod One", Enabled = true, Priority = 0, Category = "Bug Fixes & Core" },
                new() { Id = "m2", Name = "Mod Two", Enabled = false, Priority = 1, Category = "General" }
            }
        };

        var statePath = Path.Combine(_tempRoot, "profile_state.json");
        await JsonProfileService.SaveWorkspaceAsync(state, statePath);

        // Create second profile with its own theme and isolated toggle states
        var combat = JsonProfileService.CreateProfile(state, "Combat Overhaul", "Dwemer", copyCurrentSetup: true, switchTo: true);
        Assert.Equal("Combat Overhaul", state.ActiveProfileName);
        Assert.Equal("Dwemer", state.Settings.Theme);
        Assert.Equal("Dwemer", combat.Theme);

        // Modify mod toggles in Combat Overhaul
        state.Mods.First(m => m.Id == "m1").Enabled = false;
        state.Mods.First(m => m.Id == "m2").Enabled = true;

        // Switch back to Default -> restores original mods and Midnight theme
        JsonProfileService.SwitchProfile(state, "Default");
        Assert.Equal("Default", state.ActiveProfileName);
        Assert.Equal("Midnight", state.Settings.Theme);
        Assert.True(state.Mods.First(m => m.Id == "m1").Enabled);
        Assert.False(state.Mods.First(m => m.Id == "m2").Enabled);

        // Switch to Combat Overhaul -> restores swapped toggles and Dwemer theme
        JsonProfileService.SwitchProfile(state, "Combat Overhaul");
        Assert.Equal("Dwemer", state.Settings.Theme);
        Assert.False(state.Mods.First(m => m.Id == "m1").Enabled);
        Assert.True(state.Mods.First(m => m.Id == "m2").Enabled);

        // Reload persisted state from disk cleanly
        await JsonProfileService.SaveWorkspaceAsync(state, statePath);
        var loaded = await JsonProfileService.LoadWorkspaceAsync(statePath);
        Assert.Equal(2, loaded.Profiles.Count);
        Assert.Equal("Combat Overhaul", loaded.ActiveProfileName);
        Assert.Equal("Dwemer", loaded.Settings.Theme);

        // Rename & Delete safety
        JsonProfileService.RenameProfile(loaded, "Combat Overhaul", "Combat V2");
        Assert.Equal("Combat V2", loaded.ActiveProfileName);
        var activeAfterDelete = JsonProfileService.DeleteProfile(loaded, "Combat V2");
        Assert.Equal("Default", activeAfterDelete);
        Assert.Equal("Midnight", loaded.Settings.Theme);
        Assert.Throws<InvalidOperationException>(() => JsonProfileService.DeleteProfile(loaded, "Default"));
    }

    [Fact]
    public void ConflictAnalyzer_CachedFastToggleMatchesUncached()
    {
        var modA = Path.Combine(_tempRoot, "CacheModA");
        var modB = Path.Combine(_tempRoot, "CacheModB");
        Directory.CreateDirectory(Path.Combine(modA, "textures"));
        Directory.CreateDirectory(Path.Combine(modB, "textures"));
        File.WriteAllText(Path.Combine(modA, "textures", "a.dds"), "A");
        File.WriteAllText(Path.Combine(modB, "textures", "a.dds"), "B");

        var mods = new List<ModEntry>
        {
            new() { Id = "ca", Name = "CacheModA", Enabled = true, Priority = 0, SourcePath = modA },
            new() { Id = "cb", Name = "CacheModB", Enabled = true, Priority = 1, SourcePath = modB }
        };

        var cached1 = ConflictAnalyzer.Analyze(mods, useCache: true);
        Assert.Single(cached1.Conflicts);

        mods[1].Enabled = false;
        var cached2 = ConflictAnalyzer.Analyze(mods, useCache: true);
        Assert.Empty(cached2.Conflicts);
    }

    [Fact]
    public void LootService_ComputesAuthenticRegularAndEslPluginSlotsAndOver254Warning()
    {
        var list = new List<PluginEntry>
        {
            new() { FileName = "Skyrim.esm", Enabled = true, LoadOrder = 0, IsMaster = true, IsLight = false },
            new() { FileName = "Update.esm", Enabled = true, LoadOrder = 1, IsMaster = true, IsLight = false },
            new() { FileName = "DisabledMod.esp", Enabled = false, LoadOrder = 2, IsLight = false },
            new() { FileName = "LightFix.esl", Enabled = true, LoadOrder = 3, IsLight = true },
            new() { FileName = "LightPatch.esp", Enabled = true, LoadOrder = 4, IsLight = true }
        };

        for (int i = 0; i < 253; i++)
            list.Add(new PluginEntry { FileName = $"Extra_{i:D3}.esp", Enabled = true, LoadOrder = 5 + i, IsLight = false });

        var slots = LootService.ComputePluginSlots(list);
        Assert.Equal("00", slots.SlotLabels["Skyrim.esm"]);
        Assert.Equal("01", slots.SlotLabels["Update.esm"]);
        Assert.Equal("-", slots.SlotLabels["DisabledMod.esp"]);
        Assert.Equal("FE 000", slots.SlotLabels["LightFix.esl"]);
        Assert.Equal("FE 001", slots.SlotLabels["LightPatch.esp"]);
        Assert.Equal("FD", slots.SlotLabels["Extra_251.esp"]);
        Assert.Equal("OVER!", slots.SlotLabels["Extra_252.esp"]);
        Assert.Equal(255, slots.RegularActiveCount);
        Assert.Equal(2, slots.LightActiveCount);
        Assert.True(slots.IsOverRegularSlotLimit);
        Assert.False(slots.IsOverLightSlotLimit);
    }

    [Fact]
    public async Task DeploymentService_TracksPendingChangesAcrossTogglesReordersAndProfileSwitchesAsync()
    {
        var settings = CreateTempSettings();
        var modA = Path.Combine(settings.StagingPath, "ModA");
        var modB = Path.Combine(settings.StagingPath, "ModB");
        Directory.CreateDirectory(modA);
        Directory.CreateDirectory(modB);
        File.WriteAllText(Path.Combine(modA, "a.txt"), "A");
        File.WriteAllText(Path.Combine(modB, "b.txt"), "B");

        var mods = new List<ModEntry>
        {
            new() { Id = "a", Name = "ModA", Enabled = true, Priority = 0, SourcePath = modA },
            new() { Id = "b", Name = "ModB", Enabled = true, Priority = 1, SourcePath = modB }
        };
        var plugins = new List<PluginEntry>();

        Assert.True(DeploymentService.HasPendingDeploymentChanges(settings, mods, plugins));

        var svc = new DeploymentService();
        await svc.DeployAsync(settings, mods, plugins);
        Assert.False(DeploymentService.HasPendingDeploymentChanges(settings, mods, plugins));

        // Toggling a mod creates pending changes
        mods[1].Enabled = false;
        Assert.True(DeploymentService.HasPendingDeploymentChanges(settings, mods, plugins));

        await svc.DeployAsync(settings, mods, plugins);
        Assert.False(DeploymentService.HasPendingDeploymentChanges(settings, mods, plugins));

        // Reordering priority creates pending changes
        mods[1].Enabled = true;
        mods[0].Priority = 1;
        mods[1].Priority = 0;
        Assert.True(DeploymentService.HasPendingDeploymentChanges(settings, mods, plugins));
    }

    [Fact]
    public async Task McpServer_ProfileToolsAndDiagnoseSetupWorkEndToEndAsync()
    {
        var settings = CreateTempSettings();
        var okMod = Path.Combine(settings.StagingPath, "ValidMod");
        Directory.CreateDirectory(okMod);
        WriteSyntheticTes4Plugin(Path.Combine(okMod, "BrokenPatch.esp"), 0, "Tester", "Desc", "MissingMaster.esm");

        var state = new SkylightWorkspaceState
        {
            ActiveProfileName = "Default",
            Settings = settings,
            Mods = new List<ModEntry>
            {
                new() { Id = "ok", Name = "ValidMod", Enabled = true, Priority = 0, SourcePath = okMod },
                new() { Id = "bad", Name = "BrokenFolderMod", Enabled = true, Priority = 1, SourcePath = Path.Combine(settings.StagingPath, "DoesNotExist") }
            }
        };

        var statePath = Path.Combine(_tempRoot, "mcp_profiles_state.json");
        await JsonProfileService.SaveWorkspaceAsync(state, statePath);
        var server = new McpServer(statePath);

        async Task<JsonNode?> CallToolAsync(string name, JsonObject args)
        {
            var req = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = name, ["arguments"] = args }
            }.ToJsonString();
            var sw = new StringWriter();
            await server.RunAsync(new StringReader(req), sw);
            var text = JsonNode.Parse(sw.ToString().Trim())!["result"]!["content"]![0]!["text"]!.GetValue<string>();
            return JsonNode.Parse(text);
        }

        // create_profile
        var created = await CallToolAsync("create_profile", new JsonObject
        {
            ["profileName"] = "Combat",
            ["theme"] = "Dwemer",
            ["copyCurrentSetup"] = true,
            ["switchTo"] = true
        });
        Assert.Equal("Combat", created!["activeProfile"]!.GetValue<string>());

        // set_profile_theme
        var themed = await CallToolAsync("set_profile_theme", new JsonObject
        {
            ["profileName"] = "Combat",
            ["theme"] = "Nightingale"
        });
        Assert.Equal("Nightingale", themed!["activeTheme"]!.GetValue<string>());

        // list_profiles
        var listed = await CallToolAsync("list_profiles", new JsonObject());
        Assert.Equal(2, listed!["profiles"]!.AsArray().Count);

        // switch_profile back to Default
        var switched = await CallToolAsync("switch_profile", new JsonObject { ["profileName"] = "Default" });
        Assert.Equal("Default", switched!["activeProfile"]!.GetValue<string>());

        // diagnose_setup catches missing staging dir & missing master
        var diag = await CallToolAsync("diagnose_setup", new JsonObject());
        Assert.False(diag!["healthy"]!.GetValue<bool>());
        Assert.Single(diag["missingModDirs"]!.AsArray());
        Assert.Single(diag["pluginSlots"]!["missingMasterPlugins"]!.AsArray());
    }

    [Fact]
    public async Task Settings_HiddenModColumnsAndAutoDeployOnLaunchRoundTripAsync()
    {
        var settings = CreateTempSettings();
        settings.AutoDeployOnLaunch = false;
        settings.ShowModCategories = false;
        settings.HiddenModColumns = new List<string> { "ver", "source" };
        settings.ModColumnWidths = new Dictionary<string, double> { ["name"] = 340 };

        var state = new SkylightWorkspaceState { Settings = settings };
        var path = Path.Combine(_tempRoot, "cols_state.json");
        await JsonProfileService.SaveWorkspaceAsync(state, path);

        var loaded = await JsonProfileService.LoadWorkspaceAsync(path);
        Assert.False(loaded.Settings.AutoDeployOnLaunch);
        Assert.Contains("ver", loaded.Settings.HiddenModColumns);
        Assert.Contains("source", loaded.Settings.HiddenModColumns);
        Assert.Contains("cat", loaded.Settings.HiddenModColumns);
        Assert.Equal(340, loaded.Settings.ModColumnWidths["name"]);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly string _json;
        public StubHttpHandler(string json) => _json = json;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_json, Encoding.UTF8, "application/json")
            });
    }
}
