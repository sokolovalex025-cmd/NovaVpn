package com.nova.android.core;

import org.junit.Test;
import static org.junit.Assert.*;

public class OvpnProfileParserTest {
    @Test public void extractsRemoteHostAndPortAndName() {
        String ovpn="client\nremote nl.example.com 443\nproto tcp\n";
        OvpnProfileParser.Result r=OvpnProfileParser.parse(ovpn,"profile.ovpn");
        assertEquals("nl.example.com",r.host);
        assertEquals(443,r.port);
        assertEquals("nl.example.com",r.suggestedName);
    }

    @Test public void rejectsPlainTextThatIsNotAnOpenVpnProfile() {
        try { OvpnProfileParser.parse("hello world","x.ovpn"); fail("expected IllegalArgumentException"); }
        catch(IllegalArgumentException expected) {}
    }

    @Test public void acceptsProfilesWithoutRemoteWhenTheyHaveOpenVpnDirectives() {
        OvpnProfileParser.Result r=OvpnProfileParser.parse("client\ndev tun\nproto udp\n","mobile.ovpn");
        assertEquals("",r.host);
        assertEquals(1194,r.port);
        assertEquals("mobile",r.suggestedName);
    }

    @Test public void rejectsEmptyProfile() {
        try { OvpnProfileParser.parse("  \n","x.ovpn"); fail("expected IllegalArgumentException"); }
        catch(IllegalArgumentException expected) {}
    }
}
