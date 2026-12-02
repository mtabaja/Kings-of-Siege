package com.kingsofsiege.auth;

import android.app.Activity;
import android.os.CancellationSignal;
import android.util.Log;

import androidx.credentials.ClearCredentialStateRequest;
import androidx.credentials.Credential;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.CustomCredential;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.ClearCredentialException;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;
import androidx.credentials.exceptions.NoCredentialException;

import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;

import java.util.concurrent.Executor;
import java.util.concurrent.Executors;

/**
 * Kings of Siege: Google Sign-In through Android Credential Manager.
 * Unity calls signIn(...) and receives the Google ID token through Listener,
 * then signs in to Firebase with it (see Assets/scripts/Auth/KoSGoogleSignIn.cs).
 */
public final class KoSGoogleSignIn {
    private static final String TAG = "KoSGoogleSignIn";
    private static final Executor EXEC = Executors.newSingleThreadExecutor();

    public interface Listener {
        void onSuccess(String idToken, String email, String displayName);
        void onError(String code, String message);
    }

    /** The web client id the Firebase plugin generates from google-services.json (empty when Google is not enabled). */
    public static String getDefaultWebClientId(Activity activity) {
        try {
            int id = activity.getResources().getIdentifier("default_web_client_id", "string", activity.getPackageName());
            return id != 0 ? activity.getString(id) : "";
        } catch (Throwable t) {
            return "";
        }
    }

    public static void signIn(final Activity activity, final String webClientId, final Listener listener) {
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    GetSignInWithGoogleOption option = new GetSignInWithGoogleOption.Builder(webClientId).build();
                    GetCredentialRequest request = new GetCredentialRequest.Builder().addCredentialOption(option).build();
                    CredentialManager manager = CredentialManager.create(activity);
                    manager.getCredentialAsync(activity, request, new CancellationSignal(), EXEC,
                            new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                                @Override
                                public void onResult(GetCredentialResponse response) {
                                    Credential c = response.getCredential();
                                    if (c instanceof CustomCredential
                                            && GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL.equals(c.getType())) {
                                        try {
                                            GoogleIdTokenCredential g = GoogleIdTokenCredential.createFrom(c.getData());
                                            String name = g.getDisplayName() != null ? g.getDisplayName() : "";
                                            listener.onSuccess(g.getIdToken(), g.getId(), name);
                                        } catch (Exception e) {
                                            listener.onError("parse", String.valueOf(e.getMessage()));
                                        }
                                    } else {
                                        listener.onError("type", "Unexpected credential type: " + c.getType());
                                    }
                                }

                                @Override
                                public void onError(GetCredentialException e) {
                                    String code = e instanceof GetCredentialCancellationException ? "cancelled"
                                            : e instanceof NoCredentialException ? "no_account" : "error";
                                    Log.w(TAG, "getCredential failed: " + e.getType() + " " + e.getMessage());
                                    listener.onError(code, e.getType() + ": " + e.getMessage());
                                }
                            });
                } catch (Throwable t) {
                    Log.e(TAG, "signIn crashed", t);
                    listener.onError("error", t.toString());
                }
            }
        });
    }

    public static void signOut(final Activity activity) {
        try {
            CredentialManager.create(activity).clearCredentialStateAsync(new ClearCredentialStateRequest(),
                    new CancellationSignal(), EXEC,
                    new CredentialManagerCallback<Void, ClearCredentialException>() {
                        @Override public void onResult(Void v) { }
                        @Override public void onError(ClearCredentialException e) { Log.w(TAG, "clear failed: " + e.getMessage()); }
                    });
        } catch (Throwable t) {
            Log.w(TAG, "signOut: " + t);
        }
    }
}

// bust
