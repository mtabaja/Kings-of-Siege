using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Firebase.Auth;
using UnityEngine;
#if UNITY_IOS && KOS_APPLE_AUTH
using AppleAuth;
using AppleAuth.Enums;
using AppleAuth.Interfaces;
using AppleAuth.Native;
#endif

namespace Siege.Auth
{
    /// <summary>
    /// Sign in with Apple.
    ///  - Android (and iOS without the plugin): returns no credential, so KoSAuth uses Firebase's
    ///    web flow (FederatedOAuthProvider "apple.com").
    ///  - iOS with the free "Sign in with Apple Unity Plugin" (lupidan/apple-signin-unity) and the scripting
    ///    define KOS_APPLE_AUTH: the native Apple sheet, which App Review expects on iPhone.
    /// </summary>
    public static class KoSAppleSignIn
    {
        public struct Result
        {
            public Credential credential;   // null = use the Firebase web flow
            public bool cancelled;
            public string error;
        }

#if UNITY_IOS && KOS_APPLE_AUTH
        private static AppleAuthManager manager;
        private static AppleUpdater updater;

        private class AppleUpdater : MonoBehaviour
        {
            private void Update() { manager?.Update(); }
        }

        public static Task<Result> GetCredential()
        {
            var tcs = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!AppleAuthManager.IsCurrentPlatformSupported)
            {
                tcs.TrySetResult(new Result());
                return tcs.Task;
            }
            if (manager == null)
            {
                manager = new AppleAuthManager(new PayloadDeserializer());
                var go = new GameObject("[KoSAppleSignIn]");
                UnityEngine.Object.DontDestroyOnLoad(go);
                updater = go.AddComponent<AppleUpdater>();
            }

            string rawNonce = NewNonce();
            var args = new AppleAuthLoginArgs(LoginOptions.IncludeEmail | LoginOptions.IncludeFullName, Sha256(rawNonce));
            manager.LoginWithAppleId(args,
                credential =>
                {
                    var apple = credential as IAppleIDCredential;
                    if (apple == null || apple.IdentityToken == null)
                    {
                        tcs.TrySetResult(new Result { error = "Apple sign-in failed. Please try again." });
                        return;
                    }
                    string idToken = Encoding.UTF8.GetString(apple.IdentityToken, 0, apple.IdentityToken.Length);
                    string authCode = apple.AuthorizationCode != null ? Encoding.UTF8.GetString(apple.AuthorizationCode, 0, apple.AuthorizationCode.Length) : null;
                    tcs.TrySetResult(new Result { credential = OAuthProvider.GetCredential("apple.com", idToken, rawNonce, authCode) });
                },
                error =>
                {
                    var code = error.GetAuthorizationErrorCode();
                    if (code == AuthorizationErrorCode.Canceled) tcs.TrySetResult(new Result { cancelled = true });
                    else tcs.TrySetResult(new Result { error = "Apple sign-in failed (" + code + ")." });
                });
            return tcs.Task;
        }

        private static string NewNonce()
        {
            const string chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVXYZabcdefghijklmnopqrstuvwxyz-._";
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var sb = new StringBuilder(32);
            foreach (var b in bytes) sb.Append(chars[b % chars.Length]);
            return sb.ToString();
        }

        private static string Sha256(string input)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
#else
        public static Task<Result> GetCredential() => Task.FromResult(new Result());
#endif
    }
}
