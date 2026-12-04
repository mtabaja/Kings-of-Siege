using System.IO;
using Siege.Auth;
using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Kings of Siege > Login menu.
///  - Build Login Art: creates Assets/Resources/Auth/KoSLoginArt.asset with the game's fonts
///    (the login screen itself is built at runtime over MainMenu, no scene changes).
///  - Play-mode helpers to open the screens and reset the guest choice.
/// </summary>
public static class KoSAuthSetupTool
{
    private const string ArtPath = "Assets/Resources/Auth/KoSLoginArt.asset";

    [MenuItem("Kings of Siege/Login/Build Login Art")]
    public static void BuildArt()
    {
        Directory.CreateDirectory("Assets/Resources/Auth");
        var art = AssetDatabase.LoadAssetAtPath<KoSLoginArt>(ArtPath);
        bool created = false;
        if (art == null)
        {
            art = ScriptableObject.CreateInstance<KoSLoginArt>();
            AssetDatabase.CreateAsset(art, ArtPath);
            created = true;
        }
        art.titleFont = FindFont("TMP_TiltWarp", false) ?? art.titleFont;
        art.outlineFont = FindFont("TMP_TiltWarp_Outline", true) ?? art.outlineFont;
        if (art.bodyFont == null) art.bodyFont = TMP_Settings.defaultFontAsset;
        EditorUtility.SetDirty(art);
        AssetDatabase.SaveAssets();
        Selection.activeObject = art;
        Debug.Log("[KoSAuth] Login art " + (created ? "created" : "updated") + " at " + ArtPath +
                  ". Title font: " + (art.titleFont != null ? art.titleFont.name : "none") +
                  ", outline font: " + (art.outlineFont != null ? art.outlineFont.name : "none"));
    }

    private static TMP_FontAsset FindFont(string name, bool exact)
    {
        foreach (var guid in AssetDatabase.FindAssets(name + " t:TMP_FontAsset"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var f = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (f == null) continue;
            if (f.name == name) return f;
            if (!exact && !f.name.Contains("Outline") && f.name.StartsWith(name)) return f;
        }
        return null;
    }

    [MenuItem("Kings of Siege/Login/Open Account Screen (Play Mode)")]
    public static void OpenAccount()
    {
        if (!Application.isPlaying) { EditorUtility.DisplayDialog("Login", "Enter Play mode in MainMenu first.", "OK"); return; }
        KoSLoginScreen.OpenAccount();
    }

    [MenuItem("Kings of Siege/Login/Sign Out (Play Mode)")]
    public static async void SignOut()
    {
        if (!Application.isPlaying) { EditorUtility.DisplayDialog("Login", "Enter Play mode first.", "OK"); return; }
        await KoSAuth.SignOut();
        Debug.Log("[KoSAuth] Signed out.");
    }

    [MenuItem("Kings of Siege/Login/Reset Guest Choice (show login on next launch)")]
    public static void ResetGuest()
    {
        PlayerPrefs.DeleteKey(KoSAuth.GUEST_KEY);
        PlayerPrefs.Save();
        Debug.Log("[KoSAuth] Guest choice cleared. The login screen shows on the next MainMenu load (when signed out).");
    }
}

// bust
