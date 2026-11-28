using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

// Predicting client.
//
// Timeline: client and server share tick numbers. The client runs AHEAD of the
// server by about one-way latency plus a small input buffer, so the input for tick
// N reaches the server just before the server simulates tick N. The server reports
// how far ahead each client's inputs arrive (its ack) and the client speeds up or
// slows down its tick rate a little to keep that lead on target (Overwatch /
// Rocket League style time dilation).
//
// Prediction: each tick stores the state at the START of the tick and the input,
// then applies the local input (and each remote player's last known input) and
// steps physics. state(N) + input(N) = state(N + 1).
//
// Reconciliation: a server state for tick T is compared with the stored state for
// tick T. On a mismatch every body is reset to the server's state and ticks
// T .. now are simulated again from the stored inputs (Gambetta part II). The drawn
// cubes are smoothed so a correction does not show as a pop.
public class Client : MonoBehaviour {
    public static Client instance;
    public GameObject playerPrefab;

    public string id;
    private string ip;
    private int port;

    public bool isReady { get; private set; }
    public uint currentTick { get; private set; }

    public TcpClientController tcp { get; private set; }
    public UdpClientController udp { get; private set; }

    public Dictionary<string, Player> players = new Dictionary<string, Player>();

    private readonly StatePayload[] stateBuffer = new StatePayload[NetConfig.BufferSize];
    private readonly Inputs[] inputBuffer = new Inputs[NetConfig.BufferSize];
    private readonly float[] inputSendTime = new float[NetConfig.BufferSize];

    private float timer;
    private float tickInterval = NetConfig.TickInterval;
    // How far the clock is into the next tick; the cubes are drawn that far between ticks.
    private float renderAlpha => timer / tickInterval;

    // Newest server state received this frame; older ones are dropped.
    private ServerState pendingState;
    private bool hasServerState;
    private uint lastServerStateTick;

    // The server sends one state per tick, so ticks that never arrive are lost packets.
    private bool hasReceivedState;
    private uint firstReceivedStateTick, newestReceivedStateTick;
    private int receivedStates;
    public float statePacketLossPercent {
        get {
            if (!hasReceivedState) return 0f;
            float expected = newestReceivedStateTick - firstReceivedStateTick + 1;
            return Mathf.Max(0f, 100f * (1f - receivedStates / expected));
        }
    }

    private bool hasAck;
    private uint lastAckedInputTick;

    private bool leadInitialized;
    private float leadVariance;
    private float lastHardResyncTime = -10f;
    private const float initialTargetLead = 4f;
    private const int maxHardResyncTicks = 120;

    private bool connected;
    private bool connectionFailed;
    private float connectStartTime;
    private bool udpConnected;
    private float nextUdpHelloTime;

    public float rttMs { get; private set; }
    public float lead { get; private set; }
    public float leadAverage { get; private set; }
    public float targetLead { get; private set; } = initialTargetLead;
    public float tickRateCheck { get; private set; }

    // Shown on screen so a video can show when a key is pressed.
    public Inputs lastLocalInputs { get; private set; }

    // Demo mode -interpolation: every server state, kept to draw remote players in the past.
    private readonly ServerState[] interpolationBuffer = new ServerState[NetConfig.BufferSize];

    // Automated tests: -bot <seed> drives the player, -duration <s> quits after a while.
    private BotInput bot;
    private float quitAtTime = -1f;

    private class Counters {
        public int ticks, states, corrections, localCorrections, rewoundTicks, hardResyncs;
        public int localJumps, remoteJumps, snaps;
        public float maxError, maxLocalError, maxVisualError, maxAngleError;

        public void add(Counters other) {
            ticks += other.ticks; states += other.states; corrections += other.corrections;
            localCorrections += other.localCorrections; rewoundTicks += other.rewoundTicks;
            hardResyncs += other.hardResyncs;
            localJumps += other.localJumps; remoteJumps += other.remoteJumps;
            snaps += other.snaps;
            maxError = Mathf.Max(maxError, other.maxError);
            maxLocalError = Mathf.Max(maxLocalError, other.maxLocalError);
            maxVisualError = Mathf.Max(maxVisualError, other.maxVisualError);
            maxAngleError = Mathf.Max(maxAngleError, other.maxAngleError);
        }
    }

    private Counters second = new Counters();
    private readonly Counters total = new Counters();
    private float metricsStartTime;
    private float lastMetricsTime;

    private void Awake() {
        if (instance != null && instance != this) {
            Destroy(this.gameObject);
            return;
        }

        instance = this;
    }

    void Start() {
        if (NetConfig.HasArg("-bot") || NetConfig.HasArg("-botpattern")) {
            bot = new BotInput(NetConfig.GetInt("-bot", 1), NetConfig.HasArg("-botpattern"));
        }
        float duration = NetConfig.GetFloat("-duration", -1f);
        if (duration > 0f) quitAtTime = Time.realtimeSinceStartup + duration;

        metricsStartTime = lastMetricsTime = Time.realtimeSinceStartup;
        this.ip = InstanciateSceneController.serverIp;
        this.port = NetConfig.Port;
        this.connectStartTime = Time.realtimeSinceStartup;
        Debug.Log("Connecting to server at " + this.ip + ":" + this.port);
        connectToTcp();
    }

    // Shown on screen until the player spawns.
    public string status {
        get {
            if (isReady) return "Conectado";
            if (connected) return "Conectado, entrando na partida...";
            string target = ip + ":" + port;
            if (connectionFailed) return "Nao foi possivel conectar em " + target;
            if (Time.realtimeSinceStartup - connectStartTime > 5f) {
                return "Sem resposta de " + target + " (no PC do servidor use 127.0.0.1)";
            }
            return "Conectando em " + target + "...";
        }
    }

    void Update() {
        ThreadManager.UpdateMain();

        if (connected && !udpConnected && this.udp != null && Time.realtimeSinceStartup >= nextUdpHelloTime) {
            sendUdpHello();
        }

        if (pendingState != null) {
            ServerState state = pendingState;
            pendingState = null;
            processServerState(state);
        }

        timer = Mathf.Min(timer + Time.deltaTime, NetConfig.MaxFrameTime);
        while (timer >= tickInterval) {
            timer -= tickInterval;
            handleTick();
        }

        logMetrics();

        if (quitAtTime > 0f && Time.realtimeSinceStartup >= quitAtTime) {
            quitAtTime = -1f;
            Debug.Log("[CLIENT] test duration reached, quitting");
            Application.Quit();
        }
    }

    void handleTick() {
        if (!isReady) return;

        uint tick = currentTick;
        int index = (int)(tick % NetConfig.BufferSize);
        Player me = players[id];

        Inputs inputs = bot != null ? bot.Next(tick, me.rb.position) : Inputs.FromKeyboard(tick);
        lastLocalInputs = inputs;
        inputBuffer[index] = inputs;
        stateBuffer[index] = new StatePayload(tick, players);
        inputSendTime[index] = Time.realtimeSinceStartup;

        sendInputs(tick);
        // Demo -noprediction: nothing is simulated here; the cube only moves when a
        // server state arrives (Gambetta part I, the "dumb client").
        if (!NetConfig.NoPrediction) {
            if (NetConfig.Interpolation) placeInterpolatedRemotes();
            simulateTick(tick);
        }

        currentTick = tick + 1;
        second.ticks++;
    }

    void simulateTick(uint tick) {
        foreach (var player in players.Values) {
            if (player.rb == null) continue;
            if (player.id != id && NetConfig.Interpolation) continue; // placed from the past instead
            player.playerController.movePlayer(player.id == id ? inputFor(tick) : player.lastInputs);
        }
        foreach (var player in players.Values) player.visual?.BeforeTick();
        InstanciateSceneController.Instance.clientPhysicsScene.Simulate(NetConfig.TickInterval);
    }

    // Demo -interpolation: remote players are drawn where the server had them
    // InterpolationDelayTicks ago, blending the two states around that tick
    // (Gambetta part III). They are kinematic, so our cube collides with the past.
    void placeInterpolatedRemotes() {
        if (!hasReceivedState) return;
        uint renderTick = newestReceivedStateTick > NetConfig.InterpolationDelayTicks
            ? newestReceivedStateTick - NetConfig.InterpolationDelayTicks : 0;

        ServerState before = null, after = null;
        for (uint t = renderTick; t + 30 > renderTick && t > 0 && before == null; t--) before = stateAt(t);
        for (uint t = renderTick; t < renderTick + 30 && after == null; t++) after = stateAt(t);
        if (before == null && after == null) return;
        if (before == null) before = after;
        if (after == null) after = before;
        float blend = after.tick == before.tick ? 0f : (renderTick - before.tick) / (float)(after.tick - before.tick);

        foreach (var player in players.Values) {
            if (player.id == id || player.rb == null) continue;
            PlayerState a = before.find(player.id), b = after.find(player.id);
            if (a == null || b == null) continue;
            player.rb.MovePosition(Vector3.Lerp(a.position, b.position, blend));
            player.rb.MoveRotation(Quaternion.Slerp(a.rotation, b.rotation, blend));
        }
    }

    ServerState stateAt(uint tick) {
        ServerState state = interpolationBuffer[tick % NetConfig.BufferSize];
        return state != null && state.tick == tick ? state : null;
    }

    Inputs inputFor(uint tick) {
        Inputs inputs = inputBuffer[tick % NetConfig.BufferSize];
        return inputs != null && inputs.tick == tick ? inputs : null;
    }

    // Every input the server has not acknowledged yet, so a lost packet is covered by
    // the next one (Gaffer "Deterministic Lockstep", codersblock redundant inputs).
    void sendInputs(uint tick) {
        uint first = tick >= NetConfig.MaxRedundantInputs - 1 ? tick - (NetConfig.MaxRedundantInputs - 1) : 0;
        if (hasAck && lastAckedInputTick + 1 > first) first = lastAckedInputTick + 1;
        if (first > tick) first = tick;
        while (first < tick && inputFor(first) == null) first++;

        Packet packet = new Packet();
        packet.Write("OnClientInput");
        packet.Write(id);
        packet.Write(first);
        packet.Write((byte)(tick - first + 1));
        for (uint t = first; t <= tick; t++) {
            Inputs inputs = inputFor(t);
            packet.Write(inputs != null ? inputs.ToBits() : (byte)0);
        }

        sendUdpData(packet);
    }

    public void OnPlayerMovementState(Packet packet) {
        var state = new ServerState { tick = packet.ReadUint() };

        int count = packet.ReadInt();
        for (int i = 0; i < count; i++) state.players.Add(packet.ReadPlayerState());

        int ackCount = packet.ReadInt();
        for (int i = 0; i < ackCount; i++) {
            string playerId = packet.ReadString();
            state.acks[playerId] = packet.ReadUint();
        }

        if (!hasReceivedState) {
            hasReceivedState = true;
            firstReceivedStateTick = newestReceivedStateTick = state.tick;
        }
        if (state.tick >= firstReceivedStateTick) {
            receivedStates++;
            if (state.tick > newestReceivedStateTick) newestReceivedStateTick = state.tick;
        }

        if (NetConfig.Interpolation) interpolationBuffer[state.tick % NetConfig.BufferSize] = state;
        if (pendingState == null || state.tick > pendingState.tick) pendingState = state;
    }

    void processServerState(ServerState state) {
        if (hasServerState && state.tick <= lastServerStateTick) return;
        hasServerState = true;
        lastServerStateTick = state.tick;
        second.states++;

        foreach (var playerState in state.players) {
            if (playerState.id != id && players.TryGetValue(playerState.id, out Player remote)) {
                remote.lastInputs = Inputs.FromBits(0, playerState.inputBits);
            }
        }

        if (!isReady) {
            applyServerState(state);
            return;
        }

        if (state.acks.TryGetValue(id, out uint ack)) updateClock(state.tick, ack);

        // Not simulated by the server yet.
        if (state.find(id) == null) return;

        if (NetConfig.NoPrediction) {
            applyServerState(state);
            foreach (var player in players.Values) player.visual?.ResetInterpolation();
            return;
        }

        if (state.tick > currentTick) {
            // Server is ahead of our prediction: take its state and continue from there.
            applyServerState(state);
            foreach (var player in players.Values) player.visual?.ResetInterpolation();
            currentTick = state.tick;
            second.hardResyncs++;
            return;
        }

        // Demo -noreconciliation: keep predicting and never look at the server again.
        if (NetConfig.NoReconciliation) return;

        reconcile(state);
    }

    void updateClock(uint stateTick, uint ack) {
        if (!hasAck || ack > lastAckedInputTick) {
            int index = (int)(ack % NetConfig.BufferSize);
            if (inputBuffer[index] != null && inputBuffer[index].tick == ack) {
                float sample = (Time.realtimeSinceStartup - inputSendTime[index]) * 1000f;
                rttMs = rttMs <= 0f ? sample : rttMs * 0.9f + sample * 0.1f;
            }
            lastAckedInputTick = ack;
            hasAck = true;
        }

        // Inputs the server has queued ahead of the tick it simulates next.
        lead = (float)((long)ack - stateTick + 1);

        if (!leadInitialized) {
            leadAverage = lead;
            leadVariance = 0f;
            leadInitialized = true;
        }
        float delta = lead - leadAverage;
        leadAverage += 0.05f * delta;
        leadVariance = 0.95f * leadVariance + 0.05f * delta * delta;

        // Keep enough buffered inputs to ride out jitter: 2 ticks plus 2.5 standard deviations.
        targetLead = Mathf.Clamp(2f + 2.5f * Mathf.Sqrt(leadVariance), 2f, 30f);

        // Inputs arriving after the server needed them: jump ahead instead of waiting.
        if (lead < 0f && Time.realtimeSinceStartup - lastHardResyncTime > 1f) {
            hardResync(Mathf.Min(Mathf.CeilToInt(targetLead - lead), maxHardResyncTicks));
            return;
        }

        float error = leadAverage - targetLead;
        float dilation = Mathf.Clamp(error * 0.01f, -0.1f, 0.1f);
        tickInterval = NetConfig.TickInterval * (1f + dilation);
    }

    void hardResync(int ticks) {
        lastHardResyncTime = Time.realtimeSinceStartup;
        second.hardResyncs++;
        leadInitialized = false;

        // Skipped ticks repeat the last input, which is what the server does for them.
        Inputs last = inputFor(currentTick - 1) ?? new Inputs();
        for (int i = 0; i < ticks; i++) {
            uint t = currentTick + (uint)i;
            int index = (int)(t % NetConfig.BufferSize);
            inputBuffer[index] = last.WithTick(t);
            stateBuffer[index] = null;
            inputSendTime[index] = Time.realtimeSinceStartup;
        }
        currentTick += (uint)ticks;
        Debug.Log("[CLIENT] hard resync +" + ticks + " ticks");
    }

    void reconcile(ServerState state) {
        StatePayload predicted = stateBuffer[state.tick % NetConfig.BufferSize];
        bool mispredicted = predicted == null || predicted.tick != state.tick;
        float maxError = 0f;
        float localError = 0f;
        float maxAngleError = 0f;
        bool localWrong = predicted == null || predicted.tick != state.tick;

        if (!mispredicted) {
            foreach (var serverPlayer in state.players) {
                if (!players.ContainsKey(serverPlayer.id)) continue;
                if (NetConfig.Interpolation && serverPlayer.id != id) continue; // not predicted
                if (!predicted.playerstates.TryGetValue(serverPlayer.id, out PlayerState mine)) {
                    mispredicted = true;
                    continue;
                }

                float error = Vector3.Distance(serverPlayer.position, mine.position);
                float angle = Quaternion.Angle(serverPlayer.rotation, mine.rotation);
                bool wrong = error > NetConfig.PositionTolerance || angle > NetConfig.RotationToleranceDegrees;
                if (wrong) mispredicted = true;

                maxError = Mathf.Max(maxError, error);
                maxAngleError = Mathf.Max(maxAngleError, angle);
                if (serverPlayer.id == id) {
                    localError = error;
                    localWrong = wrong;
                }
            }
        }

        if (!mispredicted) return;

        second.corrections++;
        if (localWrong) second.localCorrections++;
        second.maxAngleError = Mathf.Max(second.maxAngleError, maxAngleError);
        second.maxError = Mathf.Max(second.maxError, maxError);
        second.maxLocalError = Mathf.Max(second.maxLocalError, localError);
        second.rewoundTicks += (int)(currentTick - state.tick);

        foreach (var player in players.Values) player.visual?.BeginCorrection();

        applyServerState(state);
        for (uint t = state.tick; t < currentTick; t++) {
            stateBuffer[t % NetConfig.BufferSize] = new StatePayload(t, players);
            simulateTick(t);
        }

        foreach (var player in players.Values) player.visual?.EndCorrection();
    }

    void applyServerState(ServerState state) {
        foreach (var serverPlayer in state.players) {
            if (!players.TryGetValue(serverPlayer.id, out Player player) || player.rb == null) continue;
            if (NetConfig.Interpolation && isReady && serverPlayer.id != id) continue; // drawn from the past
            player.rb.position = serverPlayer.position;
            player.rb.rotation = serverPlayer.rotation;
            player.rb.velocity = serverPlayer.velocity;
            player.rb.angularVelocity = serverPlayer.angularVelocity;
        }
    }

    void connectToTcp() {
        this.tcp = new TcpClientController(new TcpClient(), this.ip, this.port);
        this.tcp.connect();
    }

    public void OnConnectByTcp(Packet packet) {
        this.id = packet.ReadString();
        var player = new Player(this.id);
        player.username = bot != null ? "Bot " + this.id : "Mei";
        this.players[this.id] = player;
        this.connected = true;
        Debug.Log("[CLIENT] connected by tcp, id " + this.id);

        connectToUdp();
    }

    void connectToUdp() {
        UdpClient socketUdp = new UdpClient(((IPEndPoint)this.tcp.getSocket().Client.LocalEndPoint).Port);
        this.udp = new UdpClientController(socketUdp, this.ip, this.port);
        this.udp.connect();
        sendUdpHello();
    }

    // Repeated until the server answers, because the first datagram can be lost.
    void sendUdpHello() {
        nextUdpHelloTime = Time.realtimeSinceStartup + 0.25f;
        Packet packet = new Packet();
        packet.Write("OnConnectByUdp");
        packet.Write(this.id);
        sendUdpData(packet);
    }

    public void OnConnectByUdp(Packet packet) {
        if (udpConnected) return;
        udpConnected = true;
        requestSpawnPlayer();
    }

    void requestSpawnPlayer() {
        Packet packet = new Packet();
        packet.Write("OnRequestSpawnPlayer");
        packet.Write(this.id);
        packet.Write(this.players[this.id].username);
        packet.Write(Time.realtimeSinceStartup);
        sendTcpData(packet);
    }

    public void OnRequestSpawnPlayer(Packet packet) {
        Vector3 position = packet.ReadVector3();
        Quaternion rotation = packet.ReadQuaternion();
        uint serverTick = packet.ReadUint();
        float requestTime = packet.ReadFloat();

        // By the time our first input reaches the server it has advanced one round trip.
        float rtt = Time.realtimeSinceStartup - requestTime;
        rttMs = rtt * 1000f;
        this.currentTick = serverTick + (uint)Mathf.CeilToInt(rtt / NetConfig.TickInterval) + (uint)initialTargetLead;

        var playerGO = Instantiate(this.playerPrefab, gameObject.scene) as GameObject;
        playerGO.name = "Client player " + id;
        playerGO.transform.SetPositionAndRotation(position, rotation);

        Player me = this.players[id];
        me.rb = playerGO.GetComponent<Rigidbody>();
        me.rb.position = position;
        me.rb.rotation = rotation;
        me.rb.isKinematic = false;
        me.playerController = playerGO.GetComponent<PlayerController>();
        me.visual = VisualSmoother.Create(me.rb, Color.blue, () => renderAlpha);
        this.isReady = true;

        Debug.Log("[CLIENT] spawned at tick " + this.currentTick + " (server tick " + serverTick + ", rtt " + NetConfig.F(rttMs, "F0") + " ms)");
    }

    public void OnRequestSpawnEnemy(Packet packet) {
        var enemyId = packet.ReadString();
        var enemyName = packet.ReadString();
        Vector3 position = packet.ReadVector3();
        Quaternion rotation = packet.ReadQuaternion();

        if (enemyId == this.id || this.players.ContainsKey(enemyId)) return;

        var playerGO = Instantiate(this.playerPrefab, gameObject.scene) as GameObject;
        playerGO.name = "Client enemy " + enemyId;
        playerGO.transform.SetPositionAndRotation(position, rotation);

        Player enemyPlayer = new Player(enemyId);
        enemyPlayer.username = enemyName;
        enemyPlayer.rb = playerGO.GetComponent<Rigidbody>();
        enemyPlayer.rb.position = position;
        enemyPlayer.rb.rotation = rotation;
        enemyPlayer.rb.isKinematic = NetConfig.Interpolation;
        enemyPlayer.playerController = playerGO.GetComponent<PlayerController>();
        enemyPlayer.visual = VisualSmoother.Create(enemyPlayer.rb, Color.gray, () => renderAlpha);

        this.players.Add(enemyId, enemyPlayer);
        Debug.Log("[CLIENT] enemy " + enemyId + " (" + enemyName + ") joined");
    }

    public void OnDisconnectEnemy(Packet packet) {
        string enemyId = packet.ReadString();
        if (enemyId == this.id || !this.players.TryGetValue(enemyId, out Player enemy)) return;

        if (enemy.rb != null) Destroy(enemy.rb.gameObject);
        this.players.Remove(enemyId);
        Debug.Log("[CLIENT] enemy " + enemyId + " left");
    }

    void sendTcpData(Packet packet) {
        if (this.tcp == null) return;
        packet.WriteLength();
        this.tcp.sendData(packet);
    }

    void sendUdpData(Packet packet) {
        if (this.udp == null) return;
        packet.WriteLength();
        this.udp.sendData(packet);
    }

    void logMetrics() {
        float now = Time.realtimeSinceStartup;
        float elapsed = now - lastMetricsTime;
        if (elapsed < 1f) return;

        foreach (var player in players.Values) {
            if (player.visual == null) continue;
            second.maxVisualError = Mathf.Max(second.maxVisualError, player.visual.currentError);
            if (player.id == id) second.localJumps += player.visual.jumps;
            else second.remoteJumps += player.visual.jumps;
            second.snaps += player.visual.snaps;
            player.visual.jumps = player.visual.snaps = 0;
        }

        tickRateCheck = second.ticks / elapsed;
        if (isReady) {
            Debug.Log("[METRIC] role=client id=" + id + " t=" + NetConfig.F(now - metricsStartTime, "F1") +
                      " tick=" + currentTick + " tps=" + NetConfig.F(tickRateCheck, "F1") +
                      " rtt=" + NetConfig.F(rttMs, "F1") + " lead=" + NetConfig.F(leadAverage, "F1") +
                      " target=" + NetConfig.F(targetLead, "F1") + " states=" + second.states +
                      " corr=" + second.corrections + " localCorr=" + second.localCorrections +
                      " rewound=" + second.rewoundTicks + " maxErr=" + NetConfig.F(second.maxError, "F3") +
                      " maxLocalErr=" + NetConfig.F(second.maxLocalError, "F3") +
                      " visErr=" + NetConfig.F(second.maxVisualError, "F3") + " maxAngle=" + NetConfig.F(second.maxAngleError, "F1") +
                      " jumps=" + second.localJumps + " remoteJumps=" + second.remoteJumps +
                      " fps=" + NetConfig.F(1f / Time.smoothDeltaTime, "F0") +
                      " resync=" + second.hardResyncs +
                      " players=" + players.Count);
            total.add(second);
        }

        second = new Counters();
        lastMetricsTime = now;
    }

    public void disconnect() {
        if (!this.connected && this.tcp == null) return;
        if (!this.connected) this.connectionFailed = true;
        bool wasReady = this.isReady;
        this.connected = false;
        this.isReady = false;

        this.tcp?.disconnect();
        this.udp?.disconnect();
        this.tcp = null;
        this.udp = null;

        foreach (var player in this.players.Values) {
            if (player.rb != null) Destroy(player.rb.gameObject);
        }
        this.players.Clear();

        Debug.Log("Disconnected from server!");
        if (bot != null && wasReady) Application.Quit();
    }

    private void OnApplicationQuit() {
        Debug.Log("[SUMMARY] role=client id=" + id + " ticks=" + total.ticks + " corr=" + total.corrections +
                  " localCorr=" + total.localCorrections + " rewound=" + total.rewoundTicks +
                  " maxErr=" + NetConfig.F(total.maxError, "F3") + " maxLocalErr=" + NetConfig.F(total.maxLocalError, "F3") +
                  " visErr=" + NetConfig.F(total.maxVisualError, "F3") + " resync=" + total.hardResyncs +
                  " jumps=" + total.localJumps + " remoteJumps=" + total.remoteJumps +
                  " snaps=" + total.snaps);
        disconnect();
    }
}
