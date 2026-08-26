using System.Reflection;
using System.Text.Json.Serialization;
using IOPath = System.IO.Path;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;

namespace QuestKeyInfo;

// Loaded from config/config.json. Missing/unparsable file falls back to this
// default rather than failing the whole mod load.
public record QuestKeyInfoFileConfig
{
    [JsonPropertyName("headerText")]
    public string HeaderText { get; init; } = "Required Keys:";
}

// One entry of config/quest-keys.json - a quest and the keys required somewhere
// in it, reversed out of BetterKeys' own per-map data (each key file lists the
// quests it's used for; this is that relationship inverted and grouped by quest).
public record RequiredKeyEntry
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }
}

public record QuestKeyEntry
{
    [JsonPropertyName("quest")]
    public string? Quest { get; init; }

    [JsonPropertyName("questId")]
    public required string QuestId { get; init; }

    [JsonPropertyName("keys")]
    public required List<RequiredKeyEntry> Keys { get; init; }
}

/// <summary>
/// Appends a "Required Keys:" section, listing every key BetterKeys associates with the
/// quest, to the end of each affected quest's task description. Purely a display aid - no
/// quest condition, requirement, or reward data is touched, only the description locale
/// string.
///
/// Runs once, in memory, at server startup (OnLoadOrder.PostLoad + 1 - straight after the
/// raw database load, before anything else has touched it, same as the official
/// AfterDBLoadHook example and this author's other quest-database mods). Never writes to
/// disk, so removing this mod reverts everything on the next restart.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class QuestKeyInfoHook(
    LocaleService localeService,
    ModHelper modHelper,
    FileUtil fileUtil,
    JsonUtil jsonUtil,
    ISptLogger<QuestKeyInfoHook> logger
) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var modFolder = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var config = LoadConfig(modFolder);
        var entries = LoadQuestKeyEntries(modFolder);

        var localeDb = localeService.GetLocaleDb("en");
        var appliedCount = 0;

        foreach (var entry in entries)
        {
            var descriptionKey = $"{entry.QuestId} description";

            if (!localeDb.TryGetValue(descriptionKey, out var currentDescription))
            {
                logger.Warning(
                    $"QuestKeyInfo: no description locale found for {entry.QuestId} ({entry.Quest}) - skipping. A game/SPT update may have changed this quest's id; the mod needs re-checking against the new data.");
                continue;
            }

            var keyLines = string.Join('\n', entry.Keys.Select(k => $"- {k.Name}"));
            localeDb[descriptionKey] = $"{currentDescription}\n\n{config.HeaderText}\n{keyLines}";
            appliedCount++;
        }

        logger.Info($"QuestKeyInfo: appended required-key info to {appliedCount}/{entries.Count} quest descriptions.");

        return Task.CompletedTask;
    }

    private QuestKeyInfoFileConfig LoadConfig(string modFolder)
    {
        var configPath = IOPath.Combine(modFolder, "config", "config.json");

        if (!fileUtil.FileExists(configPath))
        {
            logger.Warning($"QuestKeyInfo: no config.json found at {configPath}, using defaults.");
            return new QuestKeyInfoFileConfig();
        }

        var config = jsonUtil.Deserialize<QuestKeyInfoFileConfig>(fileUtil.ReadFile(configPath));
        if (config is null)
        {
            logger.Warning("QuestKeyInfo: config.json failed to parse, using defaults.");
            return new QuestKeyInfoFileConfig();
        }

        return config;
    }

    private List<QuestKeyEntry> LoadQuestKeyEntries(string modFolder)
    {
        var entriesPath = IOPath.Combine(modFolder, "config", "quest-keys.json");

        if (!fileUtil.FileExists(entriesPath))
        {
            logger.Warning($"QuestKeyInfo: no quest-keys.json found at {entriesPath} - nothing to do.");
            return [];
        }

        var entries = jsonUtil.Deserialize<List<QuestKeyEntry>>(fileUtil.ReadFile(entriesPath));
        if (entries is null)
        {
            logger.Warning("QuestKeyInfo: quest-keys.json failed to parse - nothing to do.");
            return [];
        }

        return entries;
    }
}
