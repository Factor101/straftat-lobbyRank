using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HeathenEngineering.SteamworksIntegration;
using ComputerysModdingUtilities;
[assembly: StraftatMod(isVanillaCompatible: true)]

namespace OpponentStatistics
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        public static new ManualLogSource Logger;

        private static readonly AccessTools.FieldRef<Settings, LeaderboardManager> _leaderBoardRef =
            AccessTools.FieldRefAccess<Settings, LeaderboardManager>("leaderboardManager");

        private static readonly AccessTools.FieldRef<LobbyController,List<PlayerListItem>> _playerListItemsRef = AccessTools.FieldRefAccess<LobbyController, List<PlayerListItem>>("PlayerListItems");

        private static Dictionary<ulong, string> StashedNames = new();

        public void Awake()
        {
            Logger = base.Logger;
            Logger.LogInfo($"{MyPluginInfo.PLUGIN_GUID} by forrest loaded, come se fosse antani");
            var harmony = new Harmony("com.opponentstatistics.patch");
            harmony.PatchAll();
        }
        public static void ClearStashedNames(LobbyController lobby)
        {
            // better avoid clearing too often
            if (StashedNames.Count <= 5) return;
            
            var playerListItems = _playerListItemsRef(lobby);
            var unutilizedSteamIDs = StashedNames.Keys.Except(playerListItems.Select(item => item.PlayerSteamID)).ToList();
            foreach (var id in unutilizedSteamIDs)
            {
                Logger.LogMessage($"Clearing stashed name for {StashedNames[id]}");
                StashedNames.Remove(id);
                Logger.LogMessage($"stashed names are now: { string.Join(", ", StashedNames.Select(kvp => $"{kvp.Value}"))}");
            }
        }
        public static void MaybePatchName(PlayerListItem listItem)
        {
            
            if (StashedNames.TryGetValue(listItem.PlayerSteamID, out var stashedName))
            {
                listItem.PlayerNameText.text = stashedName;
            }
            else
            {
                UpdateSingleName(listItem);
            }
        }

        private static void UpdateSingleName(PlayerListItem listItem)
        {
            var lb = _leaderBoardRef(Settings.Instance);
            lb.leaderboard.GetEntries(
                [UserData.Get(listItem.PlayerSteamID)],
                delegate(LeaderboardEntry[] r, bool e)
        {
                    if (!e)
                    {
                        Logger.LogMessage($"received LB entry for {listItem.PlayerName}");
                        var entry = r[0];
                        var newName = $" {listItem.PlayerName}\n #{entry.Rank} ({entry.Score})";
                        StashedNames[listItem.PlayerSteamID]=newName;
                        listItem.PlayerNameText.text = newName;
                    }
                    else Logger.LogError("couldn't get leaderboard entry for " + listItem.PlayerName);
                });
        }

        }
    }
