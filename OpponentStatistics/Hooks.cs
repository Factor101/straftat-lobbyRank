using HarmonyLib;



namespace OpponentStatistics
{
    [HarmonyPatch(typeof(PlayerListItem))]
    [HarmonyPatch(nameof(PlayerListItem.SetPlayerValues))]
    class SetPlayerValuesHook
    {
        static void Postfix(PlayerListItem __instance) => Plugin.MaybePatchName(__instance);
    }

    [HarmonyPatch(typeof(LobbyController))]
    [HarmonyPatch(nameof(LobbyController.UpdatePlayerList))]
    class RemovePlayerHook
    {
        static void Postfix(LobbyController __instance)
        {
            Plugin.ClearStashedNames(__instance);
        }
    }
}
    
