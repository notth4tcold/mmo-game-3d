using System.Net;
using UnityEngine;

public class ServerPlayer {
    public string id { get; private set; }
    public string username { get; set; }

    public TcpServerController tcp { get; set; }
    public IPEndPoint endPointUdp { get; set; }

    public Rigidbody rb { get; set; }
    public PlayerController playerController { get; set; }
    public VisualSmoother visual { get; set; }
    public int spawnSlot { get; set; } = -1;

    // Body exists in the server scene (kinematic until active).
    public bool spawned { get; set; }
    // Being simulated with the client's inputs.
    public bool active { get; set; }
    // Tick of the first input that arrived in time; the body starts moving there,
    // the same tick the client started predicting from.
    public bool hasActivationTick { get; private set; }
    public uint activationTick { get; private set; }

    private readonly Inputs[] inputBuffer = new Inputs[NetConfig.BufferSize];
    public bool hasReceivedInput { get; private set; }
    public uint lastInputTickReceived { get; private set; }
    public Inputs lastAppliedInput { get; private set; } = new Inputs();

    // Metrics, reset every second by the server.
    public int ticksSimulated;
    public int missingInputs;
    public int lateInputs;

    public ServerPlayer(string id) {
        this.id = id;
    }

    public void receiveInput(Inputs inputs, uint serverTick) {
        if (!hasReceivedInput || inputs.tick > lastInputTickReceived) {
            lastInputTickReceived = inputs.tick;
            hasReceivedInput = true;
        }

        // The server already simulated this tick without it.
        if (inputs.tick < serverTick) {
            if (inputs.tick == lastInputTickReceived) lateInputs++;
            return;
        }

        int index = (int)(inputs.tick % NetConfig.BufferSize);
        Inputs existing = inputBuffer[index];
        if (existing != null && existing.tick == inputs.tick) return;
        inputBuffer[index] = inputs;

        if (spawned && !active && !hasActivationTick) {
            activationTick = inputs.tick;
            hasActivationTick = true;
        }
    }

    // The input for this tick; a missing one is replaced by the last input applied,
    // rather than stalling (Gaffer "State Synchronization").
    public Inputs takeInput(uint tick) {
        ticksSimulated++;
        int index = (int)(tick % NetConfig.BufferSize);
        Inputs inputs = inputBuffer[index];

        if (inputs != null && inputs.tick == tick) {
            inputBuffer[index] = null;
            lastAppliedInput = inputs;
            return inputs;
        }

        missingInputs++;
        lastAppliedInput = lastAppliedInput.WithTick(tick);
        return lastAppliedInput;
    }

    // The most recent input this player sent, which may still be queued for a later
    // tick. Other clients predict this player with it: it is newer than the last
    // applied input by the player's input lead (40-80 ms), so they guess less.
    public Inputs newestInput {
        get {
            Inputs inputs = inputBuffer[lastInputTickReceived % NetConfig.BufferSize];
            return inputs != null && inputs.tick == lastInputTickReceived ? inputs : lastAppliedInput;
        }
    }

    // Inputs queued ahead of the server: ticks serverTick .. lastInputTickReceived.
    public int bufferedInputs(uint serverTick) {
        return hasReceivedInput ? (int)((long)lastInputTickReceived - serverTick + 1) : 0;
    }

    public void disconnect() {
        tcp?.disconnect();
        tcp = null;
        endPointUdp = null;
        active = false;
    }
}
