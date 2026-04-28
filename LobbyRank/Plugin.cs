using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HeathenEngineering.SteamworksIntegration;
using ComputerysModdingUtilities;

[assembly: StraftatMod(isVanillaCompatible: true)]

namespace LobbyRank
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public partial class Plugin : BaseUnityPlugin
    {
        private new static ManualLogSource Logger;
        private static Plugin _instance;

        private static readonly Dictionary<ulong, string> StashedNames = new();
        private static readonly HashSet<ulong> InFlightFetches = new();

        public void Awake()
        {
            _instance = this;
            Logger = base.Logger;
            Logger.LogInfo($"{MyPluginInfo.PLUGIN_GUID} by forrest loaded, come se fosse antani");
            var harmony = new Harmony("com.LobbyRank.patch");
            harmony.PatchAll();
            _instance.StartCoroutine(FetchWhiteListCoroutine());
        }

        public static void ClearStashedNames(LobbyController lobby)
        {
            if (StashedNames.Count <= 4) return;

            try
            {
                var activeSteamIds = lobby.PlayerIdToListItem.Values
                        .Select(items => items.PlayerListItem.PlayerSteamID)
                        .ToHashSet();

                var unusedIds = StashedNames.Keys
                    .Except(activeSteamIds)
                    .ToList();

                foreach (var id in unusedIds)
                {
                    StashedNames.Remove(id);
                    Logger.LogInfo($"removed {id} (no longer in lobby)");
                }

                if (unusedIds.Count > 0)
                    Logger.LogInfo($"cleared {unusedIds.Count} stale entries, {StashedNames.Count} remaining ({string.Join(",", StashedNames.Values)})");
            }
            catch (Exception e)
            {
                Logger.LogError($"Error in ClearStashedNames: {e}");
            }
        }

        public static void MaybePatchName(PlayerListItem listItem)
        {
            try
            {
                if (StashedNames.TryGetValue(listItem.PlayerSteamID, out var stashedName))
                    listItem.PlayerNameText.text = stashedName;
                else
                    UpdateSingleName(listItem);
            }
            catch (Exception e)
            {
                Logger.LogError($"Error in MaybePatchName for {listItem.PlayerName}: {e}");
            }
        }

        private static void UpdateSingleName(PlayerListItem listItem)
        {
            var steamId = listItem.PlayerSteamID;  // capture now for callback to protect against stale refs

            if (!InFlightFetches.Add(steamId)) return; // early exit in case a fetch is already running
            var playerName = listItem.PlayerName;

            Logger.LogInfo($"fetching data for {playerName}  ({steamId})");

            var lb = Settings.Instance.leaderboardManager;
            if (lb?.leaderboard == null || !lb.leaderboard.Valid)
            {
                Logger.LogError($"leaderboard not ready [{playerName} ({steamId})]");
                InFlightFetches.Remove(steamId);
                return;
            }

            lb.leaderboard.GetEntries(
                [UserData.Get(steamId)],
                delegate (LeaderboardEntry[] results, bool error)
                {
                    try
                    {
                        if (error || results == null || results.Length == 0)
                        {
                            Logger.LogError($"UpdateSingleName: GetEntries failed for {playerName} ({steamId}) error={error} results={(results == null ? "null" : results.Length.ToString())}, NOT stashing");
                            return; // inFlight check fulfilled by `finally` block
                        }

                        var entry = results[0];
                        var displayRank = GetNormalizedRank(entry.Rank, steamId);
                        var newName = $"{playerName}\n{displayRank} ({entry.Score})";
                        StashedNames[steamId] = newName;

                        // prevent ui write if li is dead OR points to a different player
                        if (listItem == null || listItem.PlayerNameText == null || listItem.PlayerSteamID != steamId) // different owner could maybe happen with some aggressive pooling? 
                        {
                            Logger.LogInfo($"UpdateSingleName: skipped UI write for {playerName} ({steamId}), listItem destroyed or different owner ({listItem.PlayerSteamID})");
                            return;
                        }
                        listItem.PlayerNameText.text = newName;
                    }
                    catch (Exception e)
                    {
                        Logger.LogError($"UpdateSingleName: error in callback for {playerName} ({steamId}): {e}");
                    }
                    finally
                    {
                        InFlightFetches.Remove(steamId);
                    }
                });
        }
    }
}

// catjpg was here c:
