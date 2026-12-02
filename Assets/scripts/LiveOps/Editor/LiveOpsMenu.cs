using UnityEditor;
using UnityEngine;

namespace Siege.LiveOps.EditorTools
{
    /// <summary>Editor shortcuts for the admin panel (Kings of Siege > Live Ops).</summary>
    public static class LiveOpsMenu
    {
        private const string CARD_INVENTORY_KEY = "KoS_CardInventory_v2";
        // Firebase Hosting address of the panel (change if you add a custom domain).
        private const string AdminPanelUrl = "https://kings-of-siege.web.app/";

        [MenuItem("Kings of Siege/Live Ops/Open Admin Panel (web)")]
        private static void OpenPanel()
        {
            Application.OpenURL(AdminPanelUrl);
        }

        [MenuItem("Kings of Siege/Live Ops/Reset Cards To New Player (4 units + 4 powerups)")]
        private static void ResetCards()
        {
            if (!EditorUtility.DisplayDialog("Reset cards",
                "Delete the saved card collection on this computer? Next play you start with only the starting deck from the admin panel.",
                "Reset", "Cancel")) return;
            PlayerPrefs.DeleteKey(CARD_INVENTORY_KEY);
            PlayerPrefs.Save();
            Debug.Log("[LiveOps] Card collection reset. Press Play to start with the starting deck.");
        }

        [MenuItem("Kings of Siege/Live Ops/Clear Downloaded Config")]
        private static void ClearCache()
        {
            LiveOps.ClearCache();
            Debug.Log("[LiveOps] Cached config cleared. Next play loads the bundled config, then reads " + LiveOps.Url + " again");
        }

        [MenuItem("Kings of Siege/Live Ops/Show Config Status")]
        private static void Status()
        {
            Debug.Log("[LiveOps] url=" + LiveOps.Url + " hasConfig=" + LiveOps.HasConfig + " source=" + LiveOps.Source +
                      " version=" + LiveOps.Data.version + " lastError=" + LiveOps.LastError);
        }
    }
}
