using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SemRange = SemanticVersioning.Range;
using SemVersion = SemanticVersioning.Version;

namespace SeasonalCharacters.Server;

public record ModMetadata : IModMetadata
{
    internal const string Id = "com.seasonalcharacters.server";

    public string ModGuid { get; init; } = Id;
    public string Name { get; init; } = "Seasonal Characters";
    public string Author { get; init; } = "Sebastian";
    public string License { get; init; } = "UNLICENSED";
    public SemVersion Version { get; init; } = new("0.3.11");
    public SemRange SptVersion { get; init; } = new("~5.0.0");

    public List<string>? Contributors { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemRange>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public bool HasPrepatcher { get; init; }
}

[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public sealed class SeasonalMod(SeasonalSaves saves, ISptLogger<SeasonalMod> logger) : IOnLoad
{
    internal static SeasonalSaves Saves { get; private set; } = null!;
    internal static ISptLogger<SeasonalMod> Logger { get; private set; } = null!;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Saves = saves;
        Logger = logger;
        saves.Load();

        var harmony = new Harmony(ModMetadata.Id);
        try
        {
            harmony.PatchAll(typeof(SeasonalMod).Assembly);
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }

        saves.Enabled = true;
        logger.Info("Seasonal Characters server ready.");
        return Task.CompletedTask;
    }
}
