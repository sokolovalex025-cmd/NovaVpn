package com.nova.android.core;
import org.junit.Test; import static org.junit.Assert.*;
public class OvpnProfileParserTest {
 @Test public void extractsRemote(){OvpnProfileParser.Result r=OvpnProfileParser.parse("client\nremote nl.example.com 443\nproto tcp\n","profile.ovpn");assertEquals("nl.example.com",r.host);assertEquals(443,r.port);assertEquals("nl.example.com",r.suggestedName);}
 @Test public void rejectsEmpty(){try{OvpnProfileParser.parse(" \n","x.ovpn");fail();}catch(IllegalArgumentException expected){}}
}
