package com.nova.android.core;

import org.junit.Test;
import java.util.Arrays;
import java.util.List;
import static org.junit.Assert.*;

public class ProfileStoreTest {
    @Test public void roundTripsProfilesWithNewlinesAndFavorites() {
        List<ProfileStore.Profile> input=Arrays.asList(
            new ProfileStore.Profile("NL 🚀","nl.example.com",443,"client\nremote nl.example.com 443\n",true),
            new ProfileStore.Profile("Second","10.0.0.2",1194,"client\nremote 10.0.0.2 1194\n",false)
        );
        String encoded=ProfileStore.encode(input);
        List<ProfileStore.Profile> output=ProfileStore.decode(encoded);
        assertEquals(input.size(),output.size());
        assertEquals("NL 🚀",output.get(0).name);
        assertEquals("nl.example.com",output.get(0).host);
        assertEquals(443,output.get(0).port);
        assertTrue(output.get(0).favorite);
        assertEquals(input.get(0).profile,output.get(0).profile);
    }
}
