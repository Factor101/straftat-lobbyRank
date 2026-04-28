using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HeathenEngineering.SteamworksIntegration;
using UnityEngine;
using UnityEngine.Networking;

namespace LobbyRank
{
    public partial class Plugin
    {
        private const int LeaderboardChunkSize = 4;
        private const int ChunkRetryAttempts = 3;
        private const int NormalizedRanksCount = 10;

        private static readonly HashSet<ulong> WhitelistedSteamIDs = [];
        private static readonly List<LeaderboardEntry> CachedTop10Entries = [];
        private static readonly Dictionary<ulong, int> Top10NormalizedRanks = new();
        private static int _rankOffset;
        private static bool _isTop10Ready;
        private static bool _isFetchingRanks;

        private static IEnumerator FetchWhiteListCoroutine()
        {
            if (_isFetchingRanks) yield break;
            _isFetchingRanks = true;
            ResetComputedRanks();

            try
            {
                var request = UnityWebRequest.Get(
                    "https://raw.githubusercontent.com/C0mputery/StraftatLeaderboardWhitelist/refs/heads/main/Whitelist");

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Logger.LogError($"Whitelist fetch result: error ({request.error})");
                    yield break;
                }

                try
                {
                    var ids = request.downloadHandler.text
                        .Split('\n', '\r')
                        .Select(id => id.Trim())
                        .Where(id => !string.IsNullOrWhiteSpace(id) && ulong.TryParse(id, out _))
                        .Select(ulong.Parse);

                    WhitelistedSteamIDs.Clear();
                    WhitelistedSteamIDs.UnionWith(ids);
                    Logger.LogInfo($"Whitelist fetch result: success ({WhitelistedSteamIDs.Count} entries)");
                }
                catch (Exception e)
                {
                    Logger.LogError($"Whitelist fetch result: error (parse failed: {e.Message})");
                    yield break;
                }

                LeaderboardManager lb = null;
                yield return new WaitUntil(() =>
                {
                    if (!Settings.Instance) return false;
                    lb = Settings.Instance.leaderboardManager;
                    return lb?.leaderboard && lb.leaderboard.Valid;
                });

                yield return _instance.StartCoroutine(FetchWhitelistRanksCoroutine(lb));
            }
            finally
            {
                _isFetchingRanks = false;
            }
        }

        private static IEnumerator FetchWhitelistRanksCoroutine(LeaderboardManager lb)
        {
            ResetComputedRanks();
            var userData = WhitelistedSteamIDs.Select(UserData.Get).ToArray();
            if (userData.Length == 0)
            {
                Logger.LogError("Whitelist rank fetch result: error (whitelist is empty)");
                yield break;
            }

            var fetchedWhitelistEntries = new List<LeaderboardEntry>();
            var hadWhitelistFetchError = false;

            foreach (var chunk in ChunkUserData(userData, LeaderboardChunkSize))
            {
                var chunkSucceeded = false;

                for (var attempt = 1; attempt <= ChunkRetryAttempts; attempt++)
                {
                    var chunkDone = false;
                    var chunkError = false;
                    var chunkResults = Array.Empty<LeaderboardEntry>();

                    lb.leaderboard.GetEntries(chunk, delegate(LeaderboardEntry[] results, bool error)
                    {
                        chunkError = error;
                        chunkResults = results ?? [];
                        chunkDone = true;
                    });

                    yield return new WaitUntil(() => chunkDone);

                    if (!chunkError)
                    {
                        if (chunkResults.Length > 0)
                            fetchedWhitelistEntries.AddRange(chunkResults);
                        chunkSucceeded = true;
                        break;
                    }

                    Logger.LogError(attempt < ChunkRetryAttempts
                        ? $"Whitelist rank fetch error: chunk failed (attempt {attempt}/{ChunkRetryAttempts}), retrying"
                        : $"Whitelist rank fetch error: chunk failed after {ChunkRetryAttempts} attempts");
                }

                if (!chunkSucceeded)
                    hadWhitelistFetchError = true;
            }

            Logger.LogInfo(
                hadWhitelistFetchError
                    ? "Whitelist rank fetch result: error (one or more chunks failed)"
                    : $"Whitelist rank fetch result: success ({fetchedWhitelistEntries.Count} entries)");

            if (hadWhitelistFetchError)
                yield break;

            var whitelistedTop10 = fetchedWhitelistEntries
                .OrderBy(entry => entry.Rank)
                .Take(NormalizedRanksCount)
                .ToArray();

            for (var i = 0; i < whitelistedTop10.Length; i++)
            {
                CachedTop10Entries.Add(whitelistedTop10[i]);
                Top10NormalizedRanks[whitelistedTop10[i].User.SteamId] = i + 1;
            }

            var lastActualRank = whitelistedTop10[^1].Rank;
            _rankOffset = Math.Max(0, lastActualRank - NormalizedRanksCount);

            Logger.LogInfo($"Cheaters in top 10: {_rankOffset} (cachedTop10={CachedTop10Entries.Count})");

            _isTop10Ready = true;
            Logger.LogInfo($"top 10 ready, cleared {StashedNames.Count} cached entries");
            StashedNames.Clear();
        }

        private static string GetNormalizedRank(int rawRank, ulong steamId)
        {
            if (!_isTop10Ready) return $"~{rawRank}";

            if (Top10NormalizedRanks.TryGetValue(steamId, out var top10Rank))
                return $"<#efbf04>#{top10Rank}</color>";

            var normalizedRank = rawRank - _rankOffset;

            return normalizedRank > 10 ? $"#{normalizedRank}" : $"<#ff0000>!{rawRank}</color>";
        }

        private static void ResetComputedRanks()
        {
            _isTop10Ready = false;
            _rankOffset = 0;
            CachedTop10Entries.Clear();
            Top10NormalizedRanks.Clear();
        }

        private static List<UserData[]> ChunkUserData(UserData[] userData, int chunkSize)
        {
            var chunks = new List<UserData[]>();
            for (var i = 0; i < userData.Length; i += chunkSize)
            {
                var size = Math.Min(chunkSize, userData.Length - i);
                var chunk = new UserData[size];
                Array.Copy(userData, i, chunk, 0, size);
                chunks.Add(chunk);
            }

            return chunks;
        }

    }
}
