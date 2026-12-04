// WARNING: Do not modify! Generated file.

namespace UnityEngine.Purchasing.Security {
    public class GooglePlayTangle
    {
        private static byte[] data = System.Convert.FromBase64String("69aI4mGfZePB+jRtQxXpumTB118iHqGvPifa1xiqWBO5HioTYcuWVVwK8zTHQ83wdNxZek2mXmpcVX+uLkF2h7YDl1EJLy9+hmos3GUVvMaNP7yfjbC7tJc79TtKsLy8vLi9vguRjigQkCSFN5INunBiHeYlAvXCG4V724/CsA3iR5TLLwStyuuWjtJcf6KUaehPWIvfWks4H2kVEsVVD4DW4fezdtPBttJ0+2E47gEuFaWLWhqZIykQWxTY6uo16FaL9317QPu37gYaoxgKHevX5pFe9muID3Qc4T+8sr2NP7y3vz+8vL0dR8uwAlwaO1XIYhKnkBDUNb956l5TD7pksvOqXTnyKAsjQq4OesxuIibI9ikfev2XnlXaofrDXr++vL28");
        private static int[] order = new int[] { 12,8,9,6,12,12,6,11,13,11,11,13,12,13,14 };
        private static int key = 189;

        public static readonly bool IsPopulated = true;

        public static byte[] Data() {
        	if (IsPopulated == false)
        		return null;
            return Obfuscator.DeObfuscate(data, order, key);
        }
    }
}
