package com.nova.android.core;

public final class VpnStateMachine {
    public enum State { IDLE, PREPARING, CONNECTING, CONNECTED, STOPPING, ERROR }
    private State state = State.IDLE;
    public State state() { return state; }
    public void start() { require(State.IDLE, State.ERROR); state = State.PREPARING; }
    public void connecting() { require(State.PREPARING); state = State.CONNECTING; }
    public void connected() { require(State.CONNECTING); state = State.CONNECTED; }
    public void failed() { require(State.PREPARING, State.CONNECTING, State.CONNECTED, State.STOPPING); state = State.ERROR; }
    public void stop() { if (state == State.IDLE) return; state = State.STOPPING; state = State.IDLE; }
    private void require(State... allowed) { for (State s : allowed) if (state == s) return; throw new IllegalStateException("Invalid VPN transition from " + state); }
}
