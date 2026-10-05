package com.nova.android.core;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Base64;
import java.util.Collections;
import java.util.List;

public final class ProfileStore {
    private ProfileStore() {}

    public static final class Profile {
        public final String name;
        public final String host;
        public final int port;
        public final String profile;
        public final boolean favorite;

        public Profile(String name, String host, int port, String profile, boolean favorite) {
            this.name=name; this.host=host; this.port=port; this.profile=profile; this.favorite=favorite;
        }
    }

    public static String encode(List<Profile> profiles) {
        StringBuilder out=new StringBuilder();
        for(Profile p:profiles){
            if(out.length()>0) out.append('\n');
            out.append(b64(p.name)).append('\t').append(b64(p.host)).append('\t')
               .append(p.port).append('\t').append(p.favorite?'1':'0').append('\t').append(b64(p.profile));
        }
        return out.toString();
    }

    public static List<Profile> decode(String encoded) {
        if(encoded==null||encoded.trim().isEmpty()) return Collections.emptyList();
        List<Profile> result=new ArrayList<>();
        for(String line:encoded.split("\\R")){
            if(line.trim().isEmpty()) continue;
            String[] parts=line.split("\\t",-1);
            if(parts.length!=5) continue;
            try{
                result.add(new Profile(unb64(parts[0]),unb64(parts[1]),Integer.parseInt(parts[2]),unb64(parts[4]),"1".equals(parts[3])));
            }catch(RuntimeException ignored){}
        }
        return result;
    }

    private static String b64(String value){return Base64.getEncoder().withoutPadding().encodeToString(value.getBytes(StandardCharsets.UTF_8));}
    private static String unb64(String value){return new String(Base64.getDecoder().decode(value),StandardCharsets.UTF_8);}
}
