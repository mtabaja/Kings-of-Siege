using TMPro;
using UnityEngine;

namespace Siege.Auth
{
    /// <summary>
    /// Fonts and optional art for the login screen, loaded from Resources/Auth/KoSLoginArt.
    /// Created by Kings of Siege > Login > Build Login Art. Everything is optional: missing
    /// entries fall back to TextMesh Pro's default font and procedural sprites.
    /// </summary>
    [CreateAssetMenu(menuName = "Kings of Siege/Login Art", fileName = "KoSLoginArt")]
    public class KoSLoginArt : ScriptableObject
    {
        [Tooltip("Headings (TMP_TiltWarp).")]
        public TMP_FontAsset titleFont;
        [Tooltip("Headings with outline (TMP_TiltWarp_Outline).")]
        public TMP_FontAsset outlineFont;
        [Tooltip("Readable font for typed text (email, password). Empty = TMP default.")]
        public TMP_FontAsset bodyFont;
        [Tooltip("Optional crest / logo shown above the title. Empty = procedural shield.")]
        public Sprite crest;
        [Tooltip("Optional game logo (crest + name in one image, e.g. UIPACK/bannerKINGOFSEIGE). Replaces the crest and title text.")]
        public Sprite logo;
        [Tooltip("Optional ribbon behind the title.")]
        public Sprite ribbon;
        [Tooltip("Optional: Google 'G' logo. Empty = coloured text G.")]
        public Sprite googleLogo;
        [Tooltip("Firebase Web client id for Google Sign-In. Empty = read from google-services.json.")]
        public string webClientId = "";
    }
}


// bust8
