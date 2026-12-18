using System.Net.Http.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT;

namespace SeasonalCharacters.Client;

[BepInPlugin("com.seasonalcharacters.client", "Seasonal Characters", "0.3.12")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger { get; private set; } = null!;

    public override void Load()
    {
        Logger = Log;

        var creation = new ProfileCreationPatch();
        var backend = new BackendSessionPatch();
        var selection = new CharacterSelectionPatch();
        var raid = new SeasonalRaidMatchingPatch();
        var board = new WebsiteBoardPatch();
        var pendingBoard = new WebsiteBoardPendingPatch();
        try
        {
            creation.Enable();
            backend.Enable();
            selection.Enable();
            raid.Enable();
            board.Enable();
            pendingBoard.Enable();
        }
        catch
        {
            pendingBoard.Disable();
            board.Disable();
            raid.Disable();
            selection.Disable();
            backend.Disable();
            creation.Disable();
            throw;
        }

        Log.LogInfo("Seasonal Characters client ready.");
    }
}

internal static class SeasonalSession
{
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        // A local SPT server uses a self-signed certificate.
        ServerCertificateCustomValidationCallback = (request, _, _, _) =>
            request.RequestUri?.IsLoopback == true
    })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static Uri? _server;
    private static string? _launcherSession;
    private static ProfileLink? _link;

    internal static bool SeasonalSelected { get; set; }

    internal static void SetBackend(string? backendUrl, string sessionId, EGameMode gameMode)
    {
        if (Uri.TryCreate(backendUrl, UriKind.Absolute, out var address)
            && address.IsLoopback && address.Scheme is "http" or "https")
        {
            if (_server != address)
            {
                _link = null;
                _launcherSession = null;
            }

            _server = address;
        }

        if (gameMode != EGameMode.PvpSeason && IsSessionId(sessionId) && sessionId != _link?.Seasonal)
        {
            if (_launcherSession != sessionId)
            {
                _link = null;
            }

            _launcherSession = sessionId;
        }
    }

    internal static bool TryLink(string? sessionId = null)
    {
        if (_link != null)
        {
            return true;
        }

        sessionId ??= _launcherSession;
        if (!IsSessionId(sessionId))
        {
            return false;
        }

        try
        {
            var link = Post<ProfileLink>("link", sessionId!, new { });
            if (link == null || !IsSessionId(link.Owner) || !IsSessionId(link.Seasonal)
                || link.Owner == link.Seasonal || (link.Owner != sessionId && link.Seasonal != sessionId))
            {
                return false;
            }

            _link = link;
            _launcherSession = link.Owner;
            return true;
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning($"Could not link the Seasonal save ({error.GetType().Name}).");
            return false;
        }
    }

    internal static string? GetSessionId(EGameMode mode)
    {
        return mode switch
        {
            EGameMode.PvpSeason => _link?.Seasonal,
            EGameMode.Pve => _launcherSession,
            _ => null
        };
    }

    internal static bool PrepareCreation(string actualSession, string[] perks)
    {
        if (_link == null || actualSession != _link.Seasonal)
        {
            return false;
        }

        try
        {
            return Post<CreationReply>("prepare", actualSession, new { perks })?.Ready == true;
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning($"Could not prepare Seasonal creation ({error.GetType().Name}).");
            return false;
        }
    }

    internal static Task<WebsiteStandings?> GetStandingsAsync(string sessionId, CancellationToken cancellationToken)
    {
        return SendAsync<WebsiteStandings>("standings", sessionId, new { }, cancellationToken);
    }

    private static T? Post<T>(string action, string sessionId, object body)
    {
        return SendAsync<T>(action, sessionId, body, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static async Task<T?> SendAsync<T>(string action, string sessionId, object body,
        CancellationToken cancellationToken)
    {
        if (_server == null)
        {
            throw new InvalidOperationException("The local SPT backend URL is unavailable.");
        }

        var endpoint = new Uri(_server, "/v2/shop/seasonal-characters/" + action);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Add("Cookie", "PHPSESSID=" + sessionId);
        request.Content = JsonContent.Create(body);

        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsSessionId(string? id)
    {
        return id is { Length: 24 } && id.All(Uri.IsHexDigit);
    }

    private sealed record ProfileLink(string Owner, string Seasonal);
    private sealed record CreationReply(bool Ready);
}
