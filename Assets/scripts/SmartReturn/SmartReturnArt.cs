using UnityEngine;

namespace Siege.SmartReturn
{
    /// <summary>Holds the popup art as direct asset references, so it ships in builds.</summary>
    [CreateAssetMenu(menuName = "Kings of Siege/Smart Return Art", fileName = "SmartReturnArt")]
    public class SmartReturnArt : ScriptableObject
    {
        public Sprite panel;        // UIPACK league_panel
        public Sprite titleBadge;   // UIPACK gold_badge_clean
        public Sprite button;       // UIPACK battle_button

        [Tooltip("Index matches ReturnPopupType: None, CardUpgrade, NewCard, ChestReady, LeagueReward, Nudge.")]
        public Sprite[] typeIcons = new Sprite[6];

        public Sprite chest;              // UIPACK Silver_Closed chest
        public Sprite[] leagueBadges;     // UIPACK Leagues 01_wood .. 10_kings

        public Sprite LeagueBadge(int leagueIndex)
        {
            if (leagueBadges == null || leagueBadges.Length == 0) return null;
            return leagueBadges[Mathf.Clamp(leagueIndex, 0, leagueBadges.Length - 1)];
        }

        public Sprite IconFor(ReturnPopupType type)
        {
            int i = (int)type;
            return typeIcons != null && i >= 0 && i < typeIcons.Length ? typeIcons[i] : null;
        }
    }
}
