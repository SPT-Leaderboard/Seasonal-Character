using System.Collections.Concurrent;
using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace SeasonalCharacters.Server;

[Injectable(InjectionType.Singleton)]
public sealed class SeasonalSaves(SaveServer saveServer, HashUtil hashUtil)
{
    private static readonly string Folder = Path.Combine("user", "seasonal-characters");
    private readonly SemaphoreSlim _linkLock = new(1);
    private readonly ConcurrentDictionary<MongoId, SeasonalLink> _byOwner = new();
    private readonly ConcurrentDictionary<MongoId, SeasonalLink> _bySeasonal = new();
    private readonly ConcurrentDictionary<MongoId, string[]> _pendingPerks = new();
    private readonly HashSet<string> _validPerks = new(StringComparer.Ordinal);

    internal bool Enabled { get; set; }

    internal void Load()
    {
        Directory.CreateDirectory(Folder);
        foreach (string path in Directory.EnumerateFiles(Folder, "*.json"))
        {
            var link = JsonSerializer.Deserialize<SeasonalLink>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Empty seasonal profile link.");
            var owner = new MongoId(link.Owner);
            var seasonal = new MongoId(link.Seasonal);
            if (owner.IsEmpty || seasonal.IsEmpty || owner == seasonal
                || !_byOwner.TryAdd(owner, link) || !_bySeasonal.TryAdd(seasonal, link))
            {
                throw new InvalidDataException("Invalid or duplicate seasonal profile link.");
            }
        }

        if (_byOwner.Keys.Any(_bySeasonal.ContainsKey))
        {
            throw new InvalidDataException("A seasonal save cannot own another seasonal save.");
        }

        using var catalog = JsonDocument.Parse(File.ReadAllText("SPT_Data/database/season/perks.json"));
        foreach (string group in new[] { "common", "personal" })
        {
            foreach (var perk in catalog.RootElement.GetProperty(group).EnumerateArray())
            {
                string? id = perk.GetProperty("id").GetString();
                if (id != null)
                {
                    _validPerks.Add(id);
                }
            }
        }
    }

    internal SeasonalLink? ForSession(MongoId id)
    {
        return _byOwner.GetValueOrDefault(id) ?? _bySeasonal.GetValueOrDefault(id);
    }

    internal bool IsSeasonal(MongoId id)
    {
        return _bySeasonal.ContainsKey(id);
    }

    internal bool HasProfile(MongoId id)
    {
        return !id.IsEmpty && saveServer.ProfileExists(id);
    }

    internal bool IsWiped(MongoId id)
    {
        return saveServer.GetProfile(id).ProfileInfo?.IsWiped == true;
    }

    internal async Task<SeasonalLink?> GetOrCreateAsync(MongoId session, CancellationToken cancellationToken)
    {
        if (!Enabled || !HasProfile(session))
        {
            return null;
        }

        await _linkLock.WaitAsync(cancellationToken);
        try
        {
            var link = ForSession(session);
            if (link == null)
            {
                if (IsWiped(session))
                {
                    return null;
                }

                link = new SeasonalLink(session, new MongoId(), []);
                WriteLink(link);
                _byOwner[session] = link;
                _bySeasonal[new MongoId(link.Seasonal)] = link;
            }

            var seasonalId = new MongoId(link.Seasonal);
            if (!HasProfile(seasonalId))
            {
                var original = saveServer.GetProfile(new MongoId(link.Owner)).ProfileInfo;
                saveServer.CreateProfile(new Info
                {
                    ProfileId = seasonalId,
                    ScavengerId = new MongoId(),
                    Aid = hashUtil.GenerateAccountId(),
                    Username = "Seasonal_" + link.Seasonal,
                    Edition = original?.Edition ?? throw new InvalidDataException("The PvE save has no edition."),
                    IsWiped = true
                });
            }

            if (IsWiped(seasonalId))
            {
                await saveServer.SaveProfileAsync(seasonalId);
            }

            return link;
        }
        finally
        {
            _linkLock.Release();
        }
    }

    internal bool PrepareCreation(MongoId id, string[]? ids)
    {
        if (!Enabled || !IsSeasonal(id) || !HasProfile(id) || !IsWiped(id)
            || ids == null || ids.Length > _validPerks.Count || ids.Any(id => !_validPerks.Contains(id)))
        {
            return false;
        }

        _pendingPerks[id] = ids.Distinct(StringComparer.Ordinal).ToArray();
        return true;
    }

    internal bool TakePreparedPerks(MongoId id, out string[]? ids)
    {
        return _pendingPerks.TryRemove(id, out ids);
    }

    internal void SavePerks(MongoId id, string[] ids)
    {
        var link = _bySeasonal[id] with { Perks = ids };
        WriteLink(link);
        _bySeasonal[id] = link;
        _byOwner[new MongoId(link.Owner)] = link;
    }

    private static void WriteLink(SeasonalLink link)
    {
        string path = Path.Combine(Folder, link.Owner + ".json");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(link));
        File.Move(temporary, path, overwrite: true);
    }
}

internal sealed record SeasonalLink(string Owner, string Seasonal, string[] Perks);
