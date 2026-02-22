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
        private static readonly HashSet<ulong> WhitelistedSteamIDs = new();
        private static readonly Dictionary<ulong, int> WhitelistedNormalizedRanks = new();
        private static int _top100CheatersCount;
        private static bool _isWhitelistReady;
        private static bool _isFetchingRanks;

        private static IEnumerator FetchWhiteListCoroutine()
        {
            if (_isFetchingRanks) yield break;
            _isFetchingRanks = true;

            var request = UnityWebRequest.Get(
                "https://raw.githubusercontent.com/C0mputery/StraftatLeaderboardWhitelist/refs/heads/main/Whitelist");

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Failed to fetch whitelist: {request.error}");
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
                Logger.LogInfo($"Fetched whitelist with {WhitelistedSteamIDs.Count} entries");
            }
            catch (Exception e)
            {
                Logger.LogError($"Error parsing whitelist: {e}");
                yield break;
            }

            Logger.LogInfo("Waiting for leaderboard to be ready...");
            LeaderboardManager lb = null;
            yield return new WaitUntil(() =>
            {
                if (Settings.Instance == null) return false;
                lb = _leaderBoardRef(Settings.Instance);
                return lb?.leaderboard != null && lb.leaderboard.Valid;
            });

            Logger.LogInfo("Leaderboard ready, fetching ranks...");
            yield return _instance.StartCoroutine(FetchWhitelistRanksCoroutine(lb));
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

        private static IEnumerator FetchWhitelistRanksCoroutine(LeaderboardManager lb)
        {
            var userData = WhitelistedSteamIDs.Select(UserData.Get).ToArray();
            Logger.LogInfo($"Fetching leaderboard entries for {userData.Length} whitelisted users...");

            var fetchedEntries = new List<LeaderboardEntry>();
            var hadError = false;

            foreach (var chunk in ChunkUserData(userData, 4))
            {
                var done = false;
                lb.leaderboard.GetEntries(chunk, delegate(LeaderboardEntry[] results, bool error)
                {
                    if (!error && results is { Length: > 0 })
                        fetchedEntries.AddRange(results);
                    else
                    {
                        hadError = true;
                        Logger.LogError($"Failed to fetch a whitelist chunk, error={error}");
                    }
                    done = true;
                });
                yield return new WaitUntil(() => done);
            }

            if (hadError)
                Logger.LogWarning("Some chunks failed, results may be incomplete");

            if (fetchedEntries.Count == 0)
            {
                Logger.LogError("No entries returned, aborting rank computation");
                _isFetchingRanks = false;
                yield break;
            }

            var sorted = fetchedEntries.OrderBy(r => r.Rank).ToArray();

            var lowestRank = sorted.Last().Rank;
            _top100CheatersCount = lowestRank - sorted.Length;

            WhitelistedNormalizedRanks.Clear();
            for (var i = 0; i < sorted.Length; i++)
                WhitelistedNormalizedRanks[sorted[i].User.SteamId] = i + 1;

            _isWhitelistReady = true;
            StashedNames.Clear();

            Logger.LogInfo($"Ranks ready: lowestRank={lowestRank}, count={sorted.Length}, offset={_top100CheatersCount}");
        }

        private static string GetNormalizedRank(int rawRank, ulong steamId)
        {
            if (!_isWhitelistReady) return $"~{rawRank}";

            var rank= WhitelistedNormalizedRanks.TryGetValue(steamId, out var normalizedRank)
                ? normalizedRank
                : rawRank - _top100CheatersCount;
            
            return $"#{rank}";
        }
    }
}
