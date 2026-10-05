package com.nova.android.core;

import org.junit.Test;
import static org.junit.Assert.*;

public class VpnStateMachineTest {
    @Test public void connectMovesIdleToPreparing() {
        VpnStateMachine m = new VpnStateMachine(); m.start();
        assertEquals(VpnStateMachine.State.PREPARING, m.state());
    }
    @Test public void connectedCanOnlyFollowConnecting() {
        VpnStateMachine m = new VpnStateMachine();
        try { m.connected(); fail("expected illegal transition"); }
        catch (IllegalStateException expected) { }
    }
    @Test public void failureReturnsToErrorAndStopReturnsIdle() {
        VpnStateMachine m = new VpnStateMachine(); m.start(); m.connecting(); m.failed();
        assertEquals(VpnStateMachine.State.ERROR, m.state()); m.stop();
        assertEquals(VpnStateMachine.State.IDLE, m.state());
    }
}
