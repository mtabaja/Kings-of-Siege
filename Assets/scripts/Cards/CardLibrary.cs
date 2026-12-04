using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Siege.Cards
{
    /// <summary>
    /// ScriptableObject containing ALL card definitions in the game.
    /// Create via: Assets > Create > Kings of Siege > Card Library
    /// </summary>
    [CreateAssetMenu(fileName = "CardLibrary", menuName = "Kings of Siege/Card Library")]
    public class CardLibrary : ScriptableObject
    {
        [Header("Squad Deployment (test toggle)")]
        [Tooltip("OFF = one unit per card (old behaviour). ON = each card spawns its spawnCount units with the Level 1 squad stats. Single-player only for now.")]
        [SerializeField] private bool useSquadDeployment = false;
        public bool UseSquadDeployment => useSquadDeployment;

        [Tooltip("vs-AI matches with squads on: scale each unit's HP and damage by its card level (+10% per level), for the player and the AI alike.")]
        [SerializeField] private bool applyCardLevelsVsAI = true;
        public bool ApplyCardLevelsVsAI => applyCardLevelsVsAI;

        [Header("All Cards")]
        [SerializeField] private List<CardDefinition> cards = new List<CardDefinition>();

        public IReadOnlyList<CardDefinition> Cards => cards;

        public CardDefinition GetCard(string cardId)
        {
            return cards.FirstOrDefault(c => c.cardId == cardId);
        }

        public List<CardDefinition> GetCardsByType(CardType type)
        {
            return cards.Where(c => c.cardType == type).ToList();
        }

        public List<CardDefinition> GetAllCards()
        {
            return new List<CardDefinition>(cards);
        }

#if UNITY_EDITOR
        [ContextMenu("Auto-assign Card IDs")]
        private void AutoAssignIDs()
        {
            foreach (var card in cards)
            {
                if (string.IsNullOrEmpty(card.cardId))
                    card.cardId = card.displayName.ToLower().Replace(" ", "_");
            }
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
