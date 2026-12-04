#if UNITY_EDITOR
using Siege.SmartReturn;
using UnityEditor;
using UnityEngine;

namespace Siege.SmartReturn.EditorTools
{
    /// <summary>
    /// Kings of Siege > Smart Return: preview each popup in Play Mode without waiting for a real match.
    /// </summary>
    public static class SmartReturnSetupTool
    {
        [MenuItem("Kings of Siege/Smart Return/Build Art Bank")]
        private static void BuildArtBank()
        {
            const string folder = "Assets/Resources/SmartReturn";
            const string path = folder + "/SmartReturnArt.asset";
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Resources", "SmartReturn");

            // Recreate the asset so a broken one from an earlier script version is replaced.
            if (AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
            var art = ScriptableObject.CreateInstance<SmartReturnArt>();
            AssetDatabase.CreateAsset(art, path);
            const string ui = "Assets/UIPACK/Kings_of_Siege_Home_UI_PNGs/";
            art.panel = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Panels/league_panel.png");
            art.titleBadge = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Icons/gold_badge_clean.png");
            art.button = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Panels/battle_button.png");
            // Index = ReturnPopupType: None, CardUpgrade, NewCard, ChestReady, LeagueReward, Nudge.
            art.typeIcons = new Sprite[6];
            art.typeIcons[1] = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Icons/cards.png");
            art.typeIcons[2] = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Icons/cards.png");
            art.typeIcons[3] = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Icons/rewards.png");
            art.typeIcons[4] = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Icons/rankings.png");
            art.typeIcons[5] = AssetDatabase.LoadAssetAtPath<Sprite>(ui + "Icons/shop.png");
            // Silver_Closed.png is imported as an unsliced "Multiple" sprite, so use its identical first frame.
            const string chests = "Assets/UIPACK/Kings_of_Siege_Chest_Individual_PNGs/";
            art.chest = AssetDatabase.LoadAssetAtPath<Sprite>(chests + "Silver/Animation_Frames/Silver_01.png");
            if (art.chest == null) art.chest = AssetDatabase.LoadAssetAtPath<Sprite>(chests + "Gold/Gold_Closed.png");
            string[] leagues = { "01_wood", "02_silver", "03_gold", "04_platinum", "05_tiel",
                                 "06_epic", "07_super", "08_legend", "09_champions", "10_kings" };
            art.leagueBadges = new Sprite[leagues.Length];
            for (int i = 0; i < leagues.Length; i++)
                art.leagueBadges[i] = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UIPACK/Leagues/" + leagues[i] + ".png");
            EditorUtility.SetDirty(art);
            AssetDatabase.SaveAssets();
            Debug.Log("[SmartReturn] Art bank ready at " + path + " (panel " +
                      (art.panel != null ? "set" : "MISSING") + ", button " +
                      (art.button != null ? "set" : "MISSING") + ").");
        }

        [MenuItem("Kings of Siege/Smart Return/Preview Card Upgrade Popup")]
        private static void PreviewUpgrade() => Preview(ReturnPopupType.CardUpgrade);

        [MenuItem("Kings of Siege/Smart Return/Preview New Card Popup")]
        private static void PreviewNewCard() => Preview(ReturnPopupType.NewCard);

        [MenuItem("Kings of Siege/Smart Return/Preview Chest Ready Popup")]
        private static void PreviewChest() => Preview(ReturnPopupType.ChestReady);

        [MenuItem("Kings of Siege/Smart Return/Preview League Reward Popup")]
        private static void PreviewLeague() => Preview(ReturnPopupType.LeagueReward);

        [MenuItem("Kings of Siege/Smart Return/Preview Nudge Popup")]
        private static void PreviewNudge() => Preview(ReturnPopupType.Nudge);

        private static void Preview(ReturnPopupType type)
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[SmartReturn] Enter Play Mode to preview a popup.");
                return;
            }

            // Reuse the host's text and routing so the preview matches the real popup.
            SmartReturnPopupHost.ShowPreview(type);
        }
    }
}
#endif
