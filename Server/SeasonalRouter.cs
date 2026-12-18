using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace SeasonalCharacters.Server;

[Injectable(TypePriority = 400000)]
public sealed class SeasonalRouter(JsonUtil json, HttpResponseUtil response, SeasonalSaves saves, WebsiteLeaderboard leaderboard) : StaticRouter(json,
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

    new RouteAction<EmptyRequestData>("/v2/shop/seasonal-characters/standings",
        async (_, _, session, _, cancellationToken) =>
        {
            if (!saves.IsSeasonal(session))
            {
                return json.Serialize(new { available = false })!;
            }

            var players = await leaderboard.GetPlayersAsync(cancellationToken);
            return json.Serialize(new { available = leaderboard.HasLoaded, players })!;
        }),

    // The native tab needs an active display state to show the website standings.
    new RouteAction<EmptyRequestData>("/client/leagues/state",
        (_, _, _, _, _) => ValueTask.FromResult(response.GetBody(new
        {
            rank = 1,
            changeRank = 0,
            maxRank = 1,
            playerNotified = true,
            hasRewards = false,
            roundEndTime = LeagueDisplayEnd()
        }))),

    new RouteAction<EmptyRequestData>("/client/leagues/leaderboard",
        async (_, _, _, _, cancellationToken) =>
        {
            var players = await leaderboard.GetPlayersAsync(cancellationToken);
            return response.GetBody(new
            {
                roundEndTime = LeagueDisplayEnd(),
                promoteCount = 0,
                demoteCount = 0,
                notChangedCount = players.Length,
                cohortSize = players.Length,
                players = players.Select(player => new
                {
                    place = player.Place,
                    accountId = player.AccountId,
                    nickname = player.Nickname,
                    score = player.Score,
                    memberCategory = (int)(player.AccountType switch
                    {
                        "edge_of_darkness" => MemberCategory.UniqueId,
                        "unheard_edition" => MemberCategory.Unheard,
                        _ => MemberCategory.Default
                    }),
                    prestigeLevel = 0,
                    prestigeGameMode = "pve"
                }).ToArray()
            });
        })
])
{
    private static int LeagueDisplayEnd()
    {
        return checked((int)DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds());
    }
}

public sealed class SeasonalPerkRequest : IRequestData
{
    [JsonPropertyName("perks")]
    public string[]? Perks { get; set; }

    [JsonExtensionData]
    public Dictionary<string, object>? ExtensionData { get; set; }
}
