using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace SeasonalCharacters.Server;

[Injectable(TypePriority = 400000)]
public sealed class SeasonalRouter(JsonUtil json, HttpResponseUtil response, SeasonalSaves saves) : StaticRouter(json,
[
    new RouteAction<EmptyRequestData>("/v2/shop/seasonal-characters/link",
        async (_, _, session, _, cancellationToken) =>
        {
            var link = await saves.GetOrCreateAsync(session, cancellationToken);
            return json.Serialize(link == null ? null : new { owner = link.Owner, seasonal = link.Seasonal })!;
        }),

    new RouteAction<SeasonalPerkRequest>("/v2/shop/seasonal-characters/prepare",
        (_, request, session, _, _) => ValueTask.FromResult(
            json.Serialize(new { ready = saves.PrepareCreation(session, request?.Perks) })!)),

    // Seasonal menu startup queries both routes even though SPT does not run league rounds.
    new RouteAction<EmptyRequestData>("/client/leagues/state",
        (_, _, _, _, _) => ValueTask.FromResult(response.GetBody(new
        {
            rank = 0,
            changeRank = 0,
            maxRank = 0,
            playerNotified = true,
            hasRewards = false,
            roundEndTime = (int?)null
        }))),

    new RouteAction<EmptyRequestData>("/client/leagues/leaderboard",
        (_, _, _, _, _) => ValueTask.FromResult(response.GetBody(new
        {
            roundEndTime = 0,
            promoteCount = 0,
            demoteCount = 0,
            notChangedCount = 0,
            cohortSize = 0,
            players = Array.Empty<object>()
        })))
]);

public sealed class SeasonalPerkRequest : IRequestData
{
    [JsonPropertyName("perks")]
    public string[]? Perks { get; set; }

    [JsonExtensionData]
    public Dictionary<string, object>? ExtensionData { get; set; }
}
