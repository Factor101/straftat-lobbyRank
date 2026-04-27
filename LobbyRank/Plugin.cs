using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HeathenEngineering.SteamworksIntegration;
using ComputerysModdingUtilities;
using UnityEngine;

[assembly: StraftatMod(isVanillaCompatible: true)]

namespace LobbyRank
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public partial class Plugin : BaseUnityPlugin
    {
        private new static ManualLogSource Logger;
        private static Plugin _instance;

        private static readonly AccessTools.FieldRef<Settings, LeaderboardManager> _leaderBoardRef =
            AccessTools.FieldRefAccess<Settings, LeaderboardManager>("leaderboardManager");

        private static readonly AccessTools.FieldRef<LobbyController, Dictionary<int, PlayerListItems>> _playerListItemsRef =
            AccessTools.FieldRefAccess<LobbyController, Dictionary<int, PlayerListItems>>("PlayerIdToListItem");

        private static readonly Dictionary<ulong, string> StashedNames = new();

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
            if (StashedNames.Count <= 5) return;

            try
            {
                var playerListItems = _playerListItemsRef(lobby);
                var activeSteamIds = playerListItems.Values
                        .Select(items => items.PlayerListItem.PlayerSteamID)
                        .ToHashSet();

                var unusedIds = StashedNames.Keys
                    .Except(activeSteamIds)
                    .ToList();

                foreach (var id in unusedIds)
                    StashedNames.Remove(id);

                if (unusedIds.Count > 0)
                    Logger.LogInfo($"Cleared {unusedIds.Count} stashed names, {StashedNames.Count} remaining");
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
            var playerName = listItem.PlayerName;

            var lb = _leaderBoardRef(Settings.Instance);
            if (lb?.leaderboard == null || !lb.leaderboard.Valid)
            {
                Logger.LogError($"Leaderboard not ready for {playerName} ({steamId}), skipping");
                return;
            }

            lb.leaderboard.GetEntries(
                [UserData.Get(listItem.PlayerSteamID)],
                delegate (LeaderboardEntry[] results, bool error)
                {
                    try
                    {
                        if (error || results == null || results.Length == 0)
                        {
                            Logger.LogError($"Couldn't get leaderboard entry for {listItem.PlayerName}");
                            return;
                        }

                        var entry = results[0];
                        var displayRank = GetNormalizedRank(entry.Rank, steamId);
                        var newName = $"{playerName}\n{displayRank} ({entry.Score})";
                        StashedNames[steamId] = newName;

                        // prevent ui write if li is dead OR points to a different player
                        if (listItem != null
                           && listItem.PlayerNameText != null
                           && listItem.PlayerSteamID == steamId)
                        {
                            listItem.PlayerNameText.text = newName;
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.LogError($"LobbyRank: Error in callback for {listItem.PlayerName}: {e}");
                    }
                });
        }
    }
}

// catjpg was here c:
