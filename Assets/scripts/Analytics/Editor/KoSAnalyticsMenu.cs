using Siege.Analytics;
using UnityEditor;
using UnityEngine;

namespace Siege.Analytics.EditorTools
{
    /// <summary>Kings of Siege > Analytics menu: test events and DebugView help.</summary>
    public static class KoSAnalyticsMenu
    {
        private const string AndroidPackage = "com.kingsofsiege";

        [MenuItem("Kings of Siege/Analytics/Send Test Event (Play Mode)")]
        private static void SendTest()
        {
            if (!Application.isPlaying) { Debug.LogWarning("[Analytics] Enter Play Mode first."); return; }
            KoSAnalytics.Log("debug_test_event", "from", "editor_menu", "time", System.DateTime.Now.ToString("HH:mm:ss"));
            Debug.Log("[Analytics] Ready=" + KoSAnalytics.Ready + " Failed=" + KoSAnalytics.Failed + " Crashlytics=" + KoSAnalytics.Crash.Available);
        }

        [MenuItem("Kings of Siege/Analytics/Print Recent Events (Play Mode)")]
        private static void PrintRecent()
        {
            Debug.Log("[Analytics] Screen: " + KoSAnalytics.CurrentScreen + "\nRecent events:\n  " + string.Join("\n  ", KoSAnalytics.Recent));
        }

        [MenuItem("Kings of Siege/Analytics/Copy Android DebugView Command")]
        private static void CopyAdb()
        {
            string cmd = "adb shell setprop debug.firebase.analytics.app " + AndroidPackage;
            EditorGUIUtility.systemCopyBuffer = cmd;
            Debug.Log("[Analytics] Copied to clipboard. Run it with the phone plugged in, then restart the game:\n" + cmd +
                      "\nTurn it off later with: adb shell setprop debug.firebase.analytics.app .none.");
        }

        [MenuItem("Kings of Siege/Analytics/Toggle Console Logging")]
        private static void ToggleVerbose()
        {
            KoSAnalytics.Verbose = !KoSAnalytics.Verbose;
            Debug.Log("[Analytics] Console logging " + (KoSAnalytics.Verbose ? "ON" : "OFF"));
        }
    }
}
