package com.nova.android.core;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class OvpnProfileParser {
    private static final Pattern REMOTE = Pattern.compile("(?m)^\\s*remote\\s+([^\\s#]+)(?:\\s+(\\d+))?.*$");
    private static final Pattern DIRECTIVE = Pattern.compile("(?m)^\\s*(client|dev\\s+\\S+|proto\\s+\\S+|remote\\s+\\S+|ca\\s+\\S+|cert\\s+\\S+|key\\s+\\S+|auth-user-pass(?:\\s+\\S+)?|<ca>|<cert>|<key>|<tls-auth>|<tls-crypt>)");

    public static final class Result {
        public final String host;
        public final int port;
        public final String suggestedName;
        Result(String host, int port, String suggestedName) { this.host=host; this.port=port; this.suggestedName=suggestedName; }
    }

    public static Result parse(String text, String filename) {
        if (text == null || text.trim().isEmpty()) throw new IllegalArgumentException("Empty OpenVPN profile");
        if (!DIRECTIVE.matcher(text).find()) throw new IllegalArgumentException("Not an OpenVPN profile");
        Matcher m = REMOTE.matcher(text);
        String host = "";
        int port = 1194;
        if (m.find()) { host=m.group(1); if (m.group(2)!=null) port=Integer.parseInt(m.group(2)); }
        String n = host.isEmpty() ? clean(filename) : host;
        return new Result(host, port, n);
    }

    private static String clean(String f) {
        if (f == null || f.trim().isEmpty()) return "NOVA Server";
        String n = f.replaceFirst("(?i)\\.ovpn$", "").trim();
        return n.isEmpty() ? "NOVA Server" : n;
    }
}
