using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using UnityEngine;

namespace Siege.Auth
{
    /// <summary>
    /// Kings of Siege accounts (Firebase Authentication), guest-first:
    ///  - PLAY NOW creates an anonymous Firebase account, so progress is cloud-saved from the first second.
    ///  - Linking (Google / Apple / email) upgrades that same account: same uid, same progress.
    ///  - Sign In (Google / Apple / email) recovers an existing account on a new phone.
    /// Firebase keeps the session on the device; it is tied to PlayerPrefs (SESSION_KEY) so clearing
    /// PlayerPrefs shows the first-launch screen again.
    /// </summary>
    public static class KoSAuth
    {
        public const string GUEST_KEY = "KoS_Auth_Guest";          // 1 = playing offline without any account yet
        public const string LAST_EMAIL_KEY = "KoS_Auth_LastEmail";  // pre-fills the email field
        /// <summary>Uid of the signed-in player, kept in PlayerPrefs. If PlayerPrefs is cleared the saved
        /// Firebase session is dropped too, so the login screen appears again.</summary>
        public const string SESSION_KEY = "KoS_Auth_SessionUid";

        public enum Provider { Google, Apple }

        /// <summary>Optional: the "Web client" OAuth id from Firebase (Authentication > Google > Web SDK configuration).
        /// Leave empty to read it from google-services.json (needs the Google provider enabled before you download it).</summary>
        public static string WebClientIdOverride = "";

        public static bool Ready { get; private set; }
        public static bool Available { get; private set; }
        public static string InitError { get; private set; }
        public static FirebaseAuth Auth { get; private set; }
        public static FirebaseUser User => Auth != null ? Auth.CurrentUser : null;
        public static bool SignedIn => User != null;
        public static string Uid => User != null ? User.UserId : null;

        /// <summary>Signed in with a guest (anonymous) account that is not linked to Google / Apple / email yet.</summary>
        public static bool IsAnonymous => User != null && User.IsAnonymous;
        public static bool IsLinked => User != null && !User.IsAnonymous;

        /// <summary>Raised on the main thread when the signed-in user changes (sign in, sign out).</summary>
        public static event Action OnAuthChanged;
        /// <summary>Raised after a guest account was linked (same uid). Argument: provider label.</summary>
        public static event Action<string> OnLinked;

        private static Task initTask;
        private static string lastUid;

        public static bool IsGuest
        {
            get => PlayerPrefs.GetInt(GUEST_KEY, 0) == 1;
            set { PlayerPrefs.SetInt(GUEST_KEY, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            KoSCloudSave.EnsureInstance();
            _ = InitAsync();
        }

        public static Task InitAsync() => initTask ??= DoInit();

        private static async Task DoInit()
        {
            try
            {
                var status = await FirebaseApp.CheckAndFixDependenciesAsync();
                if (status != DependencyStatus.Available)
                {
                    InitError = "Firebase dependencies: " + status;
                    Debug.LogError("[KoSAuth] " + InitError);
                }
                else
                {
                    Auth = FirebaseAuth.DefaultInstance;
                    Auth.StateChanged += OnStateChanged;
                    if (Auth.CurrentUser != null && PlayerPrefs.GetString(SESSION_KEY, "") != Auth.CurrentUser.UserId)
                    {
                        // PlayerPrefs were cleared (or belong to someone else): forget the old login
                        // without saving, so nothing empty is uploaded over the cloud save.
                        Debug.Log("[KoSAuth] No matching session in PlayerPrefs: signing out so the login screen shows.");
                        Auth.SignOut();
                    }
                    lastUid = Uid;
                    Available = true;
                    Debug.Log("[KoSAuth] Firebase ready. Signed in: " + (SignedIn ? Describe(User) : "no"));
                }
            }
            catch (Exception e)
            {
                InitError = e.Message;
                Debug.LogError("[KoSAuth] Firebase init failed: " + e);
            }
            Ready = true;
        }

        private static void OnStateChanged(object sender, EventArgs e)
        {
            string uid = Uid;
            if (uid == lastUid) return;
            lastUid = uid;
            OnAuthChanged?.Invoke();
        }

        // ───────────────────────────── Guest (PLAY NOW) ─────────────────────────────

        /// <summary>Creates the anonymous guest account. Returns null on success.</summary>
        public static async Task<string> PlayAsGuest()
        {
            string err = await EnsureReady();
            if (err != null) return err;
            if (SignedIn) return null;
            try
            {
                await Auth.SignInAnonymouslyAsync();
                AfterSignIn();
                return null;
            }
            catch (Exception e) { return Friendly(e); }
        }

        // ───────────────────────────── Email / password ─────────────────────────────

        public static async Task<string> SignInEmail(string email, string password)
        {
            string err = await EnsureReady();
            if (err != null) return err;
            try
            {
                KoSCloudSave.AskBeforeReplacingDevice = true;
                await Auth.SignInWithEmailAndPasswordAsync(email.Trim(), password);
                PlayerPrefs.SetString(LAST_EMAIL_KEY, email.Trim());
                AfterSignIn();
                return null;
            }
            catch (Exception e)
            {
                KoSCloudSave.AskBeforeReplacingDevice = false;
                // Firebase now answers a wrong email/password with INVALID_LOGIN_CREDENTIALS,
                // which some SDK builds report as "An internal error has occurred".
                string msg = Friendly(e);
                if (msg.IndexOf("internal error", StringComparison.OrdinalIgnoreCase) >= 0) return "Email or password is incorrect.";
                return msg;
            }
        }

        /// <summary>Creates an email account. A guest account is upgraded in place (keeps its progress).</summary>
        public static async Task<string> CreateAccount(string email, string password, string displayName)
        {
            string err = await EnsureReady();
            if (err != null) return err;
            try
            {
                if (IsAnonymous)
                {
                    await User.LinkWithCredentialAsync(EmailAuthProvider.GetCredential(email.Trim(), password));
                    PlayerPrefs.SetString(LAST_EMAIL_KEY, email.Trim());
                    AfterLink("Email");
                    return null;
                }
                await Auth.CreateUserWithEmailAndPasswordAsync(email.Trim(), password);
                PlayerPrefs.SetString(LAST_EMAIL_KEY, email.Trim());
                if (!string.IsNullOrWhiteSpace(displayName) && User != null)
                {
                    try { await User.UpdateUserProfileAsync(new UserProfile { DisplayName = displayName.Trim() }); }
                    catch (Exception e) { Debug.LogWarning("[KoSAuth] Could not set display name: " + e.Message); }
                }
                AfterSignIn();
                return null;
            }
            catch (Exception e) { return Friendly(e); }
        }

        public static async Task<string> SendPasswordReset(string email)
        {
            string err = await EnsureReady();
            if (err != null) return err;
            try
            {
                await Auth.SendPasswordResetEmailAsync(email.Trim());
                return null;
            }
            catch (Exception e) { return Friendly(e); }
        }

        // ───────────────────────────── Google / Apple ─────────────────────────────

        public static bool GoogleSupported => KoSGoogleSignIn.Supported;

        public static bool AppleSupported =>
#if UNITY_EDITOR
            false;
#elif UNITY_ANDROID || UNITY_IOS
            true;
#else
            false;
#endif

        /// <summary>Backwards-compatible name.</summary>
        public static Task<string> SignInGoogle() => SignInWith(Provider.Google);

        /// <summary>
        /// Google / Apple. A guest account is linked (same uid, keeps progress). If that Google / Apple login
        /// already belongs to another Kings of Siege account, we switch to it and the player picks which save to keep.
        /// Returns null on success or when the player cancelled (check SignedIn / IsLinked).
        /// </summary>
        public static async Task<string> SignInWith(Provider provider)
        {
            string err = await EnsureReady();
            if (err != null) return err;
            string label = provider == Provider.Google ? "Google" : "Apple";

            if (provider == Provider.Google && !KoSGoogleSignIn.Supported)
                return "Google sign-in works on the phone build. In the editor, use email.";
            if (provider == Provider.Apple && !AppleSupported)
                return "Apple sign-in works on the phone build. In the editor, use email.";

            try
            {
                // 1) Get a Firebase credential (or use the Firebase web flow for Apple on Android).
                Credential cred = null;
                if (provider == Provider.Google)
                {
                    var g = await KoSGoogleSignIn.SignIn(WebClientIdOverride);
                    if (!g.ok) return g.error;   // null = player closed the picker
                    cred = GoogleAuthProvider.GetCredential(g.idToken, null);
                }
                else
                {
                    var a = await KoSAppleSignIn.GetCredential();
                    if (a.cancelled) return null;
                    if (a.error != null) return a.error;
                    cred = a.credential;   // null = use the Firebase web flow
                }

                bool wasAnonymous = IsAnonymous;

                // 2) Guest: link in place.
                if (wasAnonymous)
                {
                    try
                    {
                        if (cred != null) await User.LinkWithCredentialAsync(cred);
                        else await User.LinkWithProviderAsync(AppleProvider());
                        AfterLink(label);
                        return null;
                    }
                    catch (Exception e) when (IsAlreadyInUse(e))
                    {
                        // This Google / Apple login already has its own account: sign in to it instead.
                        Debug.Log("[KoSAuth] " + label + " login already has an account; switching to it.");
                        Credential updated = UpdatedCredential(e);
                        if (updated != null) cred = updated;
                    }
                }

                // 3) Sign in (existing player, or the switch above).
                KoSCloudSave.AskBeforeReplacingDevice = true;
                if (cred != null) await Auth.SignInWithCredentialAsync(cred);
                else await Auth.SignInWithProviderAsync(AppleProvider());
                AfterSignIn();
                return null;
            }
            catch (Exception e)
            {
                KoSCloudSave.AskBeforeReplacingDevice = false;
                if (IsCancel(e)) return null;
                return Friendly(e);
            }
        }

        private static FederatedOAuthProvider AppleProvider()
        {
            var data = new FederatedOAuthProviderData();
            data.ProviderId = "apple.com";
            data.Scopes = new List<string> { "email", "name" };
            var p = new FederatedOAuthProvider();
            p.SetProviderData(data);
            return p;
        }

        private static bool IsAlreadyInUse(Exception e)
        {
            var fe = FindFirebase(e);
            if (fe == null) return false;
            var code = (AuthError)fe.ErrorCode;
            return code == AuthError.CredentialAlreadyInUse || code == AuthError.ProviderAlreadyLinked
                || (fe.Message ?? "").IndexOf("already", StringComparison.OrdinalIgnoreCase) >= 0 && code != AuthError.EmailAlreadyInUse;
        }

        private static Credential UpdatedCredential(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            {
                if (x is FirebaseAccountLinkException le && le.UserInfo != null && le.UserInfo.UpdatedCredential != null && le.UserInfo.UpdatedCredential.IsValid())
                    return le.UserInfo.UpdatedCredential;
                if (x is AggregateException ag)
                    foreach (var inner in ag.Flatten().InnerExceptions)
                    {
                        var c = UpdatedCredential(inner);
                        if (c != null) return c;
                    }
            }
            return null;
        }

        private static bool IsCancel(Exception e)
        {
            var fe = FindFirebase(e);
            string m = (fe != null ? fe.Message : e.Message) ?? "";
            return e is TaskCanceledException || m.IndexOf("cancel", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ───────────────────────────── Sign out / delete ─────────────────────────────

        /// <summary>
        /// Signs a linked player out. Saves first; returns an error (and stays signed in) if the save could
        /// not reach the cloud. On success this phone's progress is cleared, ready for a new player.
        /// </summary>
        public static async Task<string> SignOutAndClear()
        {
            if (Auth == null || User == null) return null;
            await KoSCloudSave.SaveNow("manual");
            if (KoSCloudSave.Status != KoSCloudSave.State.Saved)
                return "Can't reach the cloud. Connect to the internet so your progress is saved, then sign out.";
            if (IsGoogleUser) KoSGoogleSignIn.SignOut();
            KoSCloudSave.Suspend();
            Auth.SignOut();
            PlayerPrefs.DeleteKey(SESSION_KEY);
            IsGuest = false;
            KoSPrefsIndex.Wipe();
            KoSCloudSave.ForgetDevice();
            return null;
        }

        /// <summary>Old name kept for the editor menu: sign out without clearing.</summary>
        public static async Task SignOut()
        {
            if (Auth == null) return;
            try { await KoSCloudSave.SaveNow("sign out"); } catch (Exception) { }
            if (IsGoogleUser) KoSGoogleSignIn.SignOut();
            Auth.SignOut();
            PlayerPrefs.DeleteKey(SESSION_KEY);
            IsGuest = false;
        }

        /// <summary>Deletes the cloud save, the Firebase login and this phone's progress. Returns null on success.</summary>
        public static async Task<string> DeleteAccount()
        {
            if (Auth == null || User == null) return "You're not signed in.";
            KoSCloudSave.Suspend();
            string uid = Uid;
            try { await KoSCloudSave.DeleteCloudSave(uid); }
            catch (Exception e)
            {
                KoSCloudSave.Resume();
                Debug.LogWarning("[KoSAuth] Delete save failed: " + e.Message);
                return "Couldn't delete your save. Check your internet connection and try again.";
            }

            string note = null;
            try { await User.DeleteAsync(); }
            catch (Exception e)
            {
                Debug.LogWarning("[KoSAuth] Delete login failed: " + e.Message);
                var fe = FindFirebase(e);
                note = fe != null && (AuthError)fe.ErrorCode == AuthError.RequiresRecentLogin
                    ? "Your save was deleted. To also remove the login, sign in again and delete once more."
                    : "Your save was deleted, but the login could not be removed. Try again later.";
                if (IsGoogleUser) KoSGoogleSignIn.SignOut();
                Auth.SignOut();
            }
            PlayerPrefs.DeleteKey(SESSION_KEY);
            IsGuest = false;
            KoSPrefsIndex.Wipe();
            KoSCloudSave.ForgetDevice();
            return note == null ? null : "!" + note;   // "!" prefix = done, with a note
        }

        // ───────────────────────────── internals ─────────────────────────────

        private static void AfterSignIn()
        {
            IsGuest = false;
            if (Uid != null) PlayerPrefs.SetString(SESSION_KEY, Uid);
            PlayerPrefs.Save();
            if (lastUid == Uid) { KoSCloudSave.AskBeforeReplacingDevice = false; return; }   // StateChanged already announced it
            lastUid = Uid;
            OnAuthChanged?.Invoke();
        }

        private static void AfterLink(string label)
        {
            IsGuest = false;
            if (Uid != null) PlayerPrefs.SetString(SESSION_KEY, Uid);
            PlayerPrefs.Save();
            Debug.Log("[KoSAuth] Guest account linked with " + label + ".");
            OnLinked?.Invoke(label);
            _ = KoSCloudSave.SaveNow("manual");
        }

        private static async Task<string> EnsureReady()
        {
            await InitAsync();
            if (!Available) return "Can't reach the login service" + (string.IsNullOrEmpty(InitError) ? "." : " (" + InitError + ").");
            return null;
        }

        // ───────────────────────────── Info ─────────────────────────────

        public static bool IsGoogleUser => User != null && User.ProviderData.Any(p => p.ProviderId == "google.com");
        public static bool IsAppleUser => User != null && User.ProviderData.Any(p => p.ProviderId == "apple.com");

        public static string ProviderLabel =>
            User == null ? "Offline" : User.IsAnonymous ? "Guest" : IsGoogleUser ? "Google" : IsAppleUser ? "Apple" : "Email";

        public static string Email => User != null ? User.Email : null;

        public static string DisplayName => User != null && !string.IsNullOrEmpty(User.DisplayName) ? User.DisplayName : null;

        private static string Describe(FirebaseUser u) => u.UserId + " (" + (u.IsAnonymous ? "guest" : string.IsNullOrEmpty(u.Email) ? "no email" : u.Email) + ")";

        private static FirebaseException FindFirebase(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            {
                if (x is FirebaseException f) return f;
                if (x is AggregateException ag)
                    foreach (var inner in ag.Flatten().InnerExceptions)
                        if (inner is FirebaseException f2) return f2;
            }
            return null;
        }

        /// <summary>Turns a Firebase exception into a short message for the player.</summary>
        public static string Friendly(Exception e)
        {
            Debug.LogWarning("[KoSAuth] " + e);
            var fe = FindFirebase(e);
            if (fe == null) return "Something went wrong. Please try again.";

            switch ((AuthError)fe.ErrorCode)
            {
                case AuthError.InvalidEmail: return "That email address doesn't look right.";
                case AuthError.MissingEmail: return "Please enter your email.";
                case AuthError.MissingPassword: return "Please enter your password.";
                case AuthError.WrongPassword: return "Wrong password. Try again or reset it.";
                case AuthError.UserNotFound: return "No account with that email. Create one first.";
                case AuthError.InvalidCredential: return "Email or password is incorrect.";
                case AuthError.EmailAlreadyInUse: return "That email already has an account. Sign in instead.";
                case AuthError.WeakPassword: return "Password is too weak. Use at least 6 characters.";
                case AuthError.UserDisabled: return "This account has been disabled.";
                case AuthError.TooManyRequests: return "Too many attempts. Wait a minute and try again.";
                case AuthError.NetworkRequestFailed: return "No internet connection.";
                case AuthError.AccountExistsWithDifferentCredentials: return "This email already signed in another way. Use that method.";
                case AuthError.OperationNotAllowed: return "This sign-in method isn't enabled in Firebase yet.";
                default:
                    string m = fe.Message ?? "";
                    if (m.IndexOf("INVALID_LOGIN_CREDENTIALS", StringComparison.OrdinalIgnoreCase) >= 0) return "Email or password is incorrect.";
                    return string.IsNullOrEmpty(m) ? "Sign-in failed. Please try again." : m;
            }
        }
    }
}
