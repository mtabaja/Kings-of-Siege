package com.kingsofsiege.auth;

import android.content.Context;
import android.content.SharedPreferences;
import android.net.Uri;

import java.util.Map;

/**
 * Lists the keys Unity's PlayerPrefs has stored on this device, with their type
 * ("i" int, "f" float, "s" string), one "type\tkey" per line.
 * Used by the cloud save to find every progress key (missions, ads, road claims...).
 * Values are still read through Unity's PlayerPrefs API.
 */
public final class KoSPrefsReader {
    public static String dump(Context ctx) {
        StringBuilder sb = new StringBuilder();
        append(sb, ctx.getSharedPreferences(ctx.getPackageName() + ".v2.playerprefs", Context.MODE_PRIVATE));
        if (sb.length() == 0) append(sb, ctx.getSharedPreferences(ctx.getPackageName(), Context.MODE_PRIVATE));
        return sb.toString();
    }

    private static void append(StringBuilder sb, SharedPreferences sp) {
        if (sp == null) return;
        for (Map.Entry<String, ?> e : sp.getAll().entrySet()) {
            Object v = e.getValue();
            char t;
            if (v instanceof Integer) t = 'i';
            else if (v instanceof Float) t = 'f';
            else if (v instanceof String) t = 's';
            else continue;
            String k = e.getKey();
            try { k = Uri.decode(k); } catch (Throwable ignored) { }
            if (k == null || k.indexOf('\n') >= 0 || k.indexOf('\t') >= 0) continue;
            sb.append(t).append('\t').append(k).append('\n');
        }
    }
}

// bust
