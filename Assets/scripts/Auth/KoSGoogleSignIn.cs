using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Siege.Auth
{
    /// <summary>
    /// C# side of the Android Google Sign-In plugin (Assets/Plugins/Android/KoSGoogleSignIn.java).
    /// Uses Android Credential Manager to get a Google ID token, which KoSAuth trades for a Firebase login.
    /// </summary>
    public static class KoSGoogleSignIn
    {
        public struct Result
        {
            public bool ok;
            public string idToken, email, displayName;
            /// <summary>Null when the player simply closed the account picker.</summary>
            public string error;
        }

        private const string JavaClass = "com.kingsofsiege.auth.KoSGoogleSignIn";

#if (UNITY_ANDROID || (UNITY_IOS && KOS_GOOGLE_SIGNIN_IOS)) && !UNITY_EDITOR
        public static bool Supported => true;
#else
        public static bool Supported => false;
#endif

        public static Task<Result> SignIn(string webClientIdOverride)
        {
            var tcs = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
#if UNITY_IOS && KOS_GOOGLE_SIGNIN_IOS && !UNITY_EDITOR
            // iPhone: Google Sign-In for Unity plugin (googlesamples/google-signin-unity) + define KOS_GOOGLE_SIGNIN_IOS.
            try
            {
                Google.GoogleSignIn.Configuration = new Google.GoogleSignInConfiguration
                {
                    WebClientId = webClientIdOverride,
                    RequestIdToken = true,
                    RequestEmail = true,
                };
                Google.GoogleSignIn.DefaultInstance.SignIn().ContinueWith(t =>
                {
                    if (t.IsCanceled) tcs.TrySetResult(new Result());
                    else if (t.IsFaulted) tcs.TrySetResult(new Result { error = "Google sign-in failed. Please try again." });
                    else tcs.TrySetResult(new Result { ok = true, idToken = t.Result.IdToken, email = t.Result.Email, displayName = t.Result.DisplayName });
                });
            }
            catch (Exception e)
            {
                Debug.LogError("[KoSGoogleSignIn] " + e);
                tcs.TrySetResult(new Result { error = "Google sign-in is not available on this device." });
            }
            return tcs.Task;
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var plugin = new AndroidJavaClass(JavaClass))
                {
                    var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                    string clientId = string.IsNullOrEmpty(webClientIdOverride)
                        ? plugin.CallStatic<string>("getDefaultWebClientId", activity)
                        : webClientIdOverride;
                    if (string.IsNullOrEmpty(clientId))
                    {
                        tcs.TrySetResult(new Result { error = "Google sign-in isn't set up yet (no web client id in google-services.json)." });
                        return tcs.Task;
                    }
                    plugin.CallStatic("signIn", activity, clientId, new Listener(tcs));
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[KoSGoogleSignIn] " + e);
                tcs.TrySetResult(new Result { error = "Google sign-in is not available on this device." });
            }
#else
            tcs.TrySetResult(new Result { error = "Google sign-in works in the Android build." });
#endif
            return tcs.Task;
        }

        public static void SignOut()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var plugin = new AndroidJavaClass(JavaClass))
                {
                    plugin.CallStatic("signOut", unity.GetStatic<AndroidJavaObject>("currentActivity"));
                }
            }
            catch (Exception e) { Debug.LogWarning("[KoSGoogleSignIn] signOut: " + e.Message); }
#endif
        }

        private class Listener : AndroidJavaProxy
        {
            private readonly TaskCompletionSource<Result> tcs;
            public Listener(TaskCompletionSource<Result> tcs) : base(JavaClass + "$Listener") { this.tcs = tcs; }

            // Called from a Java thread; the awaiting code resumes on Unity's main thread.
            public void onSuccess(string idToken, string email, string displayName)
            {
                tcs.TrySetResult(new Result { ok = true, idToken = idToken, email = email, displayName = displayName });
            }

            public void onError(string code, string message)
            {
                Debug.LogWarning("[KoSGoogleSignIn] " + code + ": " + message);
                string friendly;
                switch (code)
                {
                    case "cancelled": friendly = null; break;
                    case "no_account": friendly = "No Google account on this phone. Add one in Android Settings."; break;
                    default:
                        friendly = message != null && message.Contains("10:")
                            ? "Google sign-in is not configured (check the SHA-1 fingerprint in Firebase)."
                            : "Google sign-in failed. Please try again.";
                        break;
                }
                tcs.TrySetResult(new Result { ok = false, error = friendly });
            }
        }
    }
}

// bust
