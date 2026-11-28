using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

// Authoritative server. Every tick N it applies each player's input for tick N,
// steps physics once and broadcasts the resulting state as "state at the start of
// tick N + 1", plus, per client, the highest input tick it has received (the ack).
// All game state is touched on the main thread only; sockets hand messages over
// through ThreadManager.
public class Server : MonoBehaviour {
    public static Server instance;
    public GameObject playerPrefab;

    private TcpListener tcpListener;
    private UdpServerController udpListener;
    private int port;
    private int nextPlayerId = 1;

    public uint currentTick { get; private set; }
    public Dictionary<string, ServerPlayer> players = new Dictionary<string, ServerPlayer>();

    private float timer;

    // Spread out so players never spawn inside each other. The floor is at y = -5.
    private static readonly Vector3[] spawnPoints = {
        new Vector3(-3f, -4.5f, -3f), new Vector3(3f, -4.5f, 3f),
        new Vector3(-3f, -4.5f, 3f), new Vector3(3f, -4.5f, -3f),
        new Vector3(0f, -4.5f, -3f), new Vector3(0f, -4.5f, 3f),
        new Vector3(-3f, -4.5f, 0f), new Vector3(3f, -4.5f, 0f),
    };
    private readonly bool[] spawnPointUsed = new bool[spawnPoints.Length];
    private int maxPlayers => spawnPoints.Length;

    private float metricsStartTime;
    private float lastMetricsTime;
    private int ticksSinceMetrics;
    private int stackedTicks;

    private void Awake() {
        if (instance != null && instance != this) {
            Destroy(this.gameObject);
            return;
        }

        instance = this;
    }

    void Start() {
        port = NetConfig.Port;
        startServer();
        metricsStartTime = lastMetricsTime = Time.realtimeSinceStartup;
    }

    void Update() {
        ThreadManager.UpdateMain();

        // Fix Your Timestep: accumulate real time, consume it in fixed ticks.
        timer = Mathf.Min(timer + Time.deltaTime, NetConfig.MaxFrameTime);
        while (timer >= NetConfig.TickInterval) {
            timer -= NetConfig.TickInterval;
            handleTick();
        }

        logMetrics();
    }

    void handleTick() {
        uint tick = currentTick;

        foreach (var player in players.Values) {
            if (!player.spawned) continue;
            if (!player.active && player.hasActivationTick && tick >= player.activationTick) activatePlayer(player);
            if (!player.active) continue;

            player.playerController.movePlayer(player.takeInput(tick));
        }

        foreach (var player in players.Values) player.visual?.BeforeTick();
        InstanciateSceneController.Instance.serverPhysicsScene.Simulate(NetConfig.TickInterval);
        currentTick = tick + 1;
        ticksSinceMetrics++;

        // Test metric: ticks a cube spends resting on top of another cube.
        foreach (var top in players.Values) {
            if (!top.active || Mathf.Abs(top.rb.velocity.y) > 0.5f) continue;
            foreach (var bottom in players.Values) {
                if (bottom == top || !bottom.active) continue;
                Vector3 d = top.rb.position - bottom.rb.position;
                if (d.y > 0.8f && d.y < 1.2f && Mathf.Abs(d.x) < 1f && Mathf.Abs(d.z) < 1f) {
                    stackedTicks++;
                    break;
                }
            }
        }

        broadcastState();
    }

    void broadcastState() {
        var activePlayers = players.Values.Where(p => p.active).ToList();
        var spawnedPlayers = players.Values.Where(p => p.spawned && p.hasReceivedInput).ToList();

        Packet packet = new Packet();
        packet.Write("OnPlayerMovementState");
        packet.Write(currentTick);

        packet.Write(activePlayers.Count);
        foreach (var player in activePlayers) {
            var state = new PlayerState(player.id, player.rb) { inputBits = player.newestInput.ToBits() };
            packet.Write(state);
        }

        // Acks, including players still waiting to activate, so they can sync their clock.
        packet.Write(spawnedPlayers.Count);
        foreach (var player in spawnedPlayers) {
            packet.Write(player.id);
            packet.Write(player.lastInputTickReceived);
        }

        sendUdpDataToAll(packet);
    }

    void activatePlayer(ServerPlayer player) {
        player.active = true;
        player.rb.isKinematic = false;
        Debug.Log("[SERVER] player " + player.id + " active at tick " + currentTick);

        // Everyone else spawns this player now; it joined the simulation.
        sendTcpDataToAll(player.id, spawnEnemyPacket(player));
    }

    void startServer() {
        this.udpListener = new UdpServerController(new UdpClient(this.port));
        this.udpListener.connect();

        this.tcpListener = new TcpListener(IPAddress.Any, this.port);
        this.tcpListener.Start();
        this.tcpListener.BeginAcceptTcpClient(new System.AsyncCallback(tcpConnectCallback), null);

        Debug.Log("Server started! port " + this.port);
    }

    private void tcpConnectCallback(System.IAsyncResult result) {
        TcpClient socket;
        try {
            socket = this.tcpListener.EndAcceptTcpClient(result);
        } catch (System.ObjectDisposedException) {
            return;
        }
        this.tcpListener.BeginAcceptTcpClient(new System.AsyncCallback(tcpConnectCallback), null);

        ThreadManager.ExecuteOnMainThread(() => onTcpClientConnected(socket));
    }

    private void onTcpClientConnected(TcpClient socket) {
        if (this.players.Count >= this.maxPlayers) {
            Debug.Log("Server is full.");
            socket.Close();
            return;
        }

        // Short numeric ids: they are sent for every player in every state packet.
        string newPlayerId = (this.nextPlayerId++).ToString(CultureInfo.InvariantCulture);
        ServerPlayer player = new ServerPlayer(newPlayerId);
        player.tcp = new TcpServerController(socket, newPlayerId);
        this.players.Add(player.id, player);
        player.tcp.connect();

        Packet packet = new Packet();
        packet.Write("OnConnectByTcp");
        packet.Write(player.id);
        sendTcpData(player.id, packet);

        // Players already in the game.
        foreach (var other in this.players.Values) {
            if (other.active && other.id != player.id) sendTcpData(player.id, spawnEnemyPacket(other));
        }

        Debug.Log("[SERVER] player " + player.id + " connected by tcp (" + this.players.Count + " connected)");
    }

    private Packet spawnEnemyPacket(ServerPlayer player) {
        Packet packet = new Packet();
        packet.Write("OnRequestSpawnEnemy");
        packet.Write(player.id);
        packet.Write(player.username ?? "");
        packet.Write(player.rb.position);
        packet.Write(player.rb.rotation);
        return packet;
    }

    public void OnConnectByUdp(string id, Packet packet) {
        Packet reply = new Packet();
        reply.Write("OnConnectByUdp");
        sendUdpData(id, reply);
    }

    public void OnRequestSpawnPlayer(Packet packet) {
        string id = packet.ReadString();
        string username = packet.ReadString();
        float clientTime = packet.ReadFloat();

        if (!this.players.TryGetValue(id, out ServerPlayer player) || player.spawned) return;
        player.username = username;

        int slot = System.Array.IndexOf(this.spawnPointUsed, false);
        if (slot < 0) slot = 0;
        this.spawnPointUsed[slot] = true;
        player.spawnSlot = slot;

        Vector3 position = spawnPoints[slot];
        Quaternion rotation = Quaternion.identity;

        var go = Instantiate(this.playerPrefab, gameObject.scene) as GameObject;
        go.name = "Server player " + id;
        go.GetComponent<Renderer>().material.color = Color.red;
        go.transform.SetPositionAndRotation(position, rotation);

        player.rb = go.GetComponent<Rigidbody>();
        player.rb.position = position;
        player.rb.rotation = rotation;
        player.rb.isKinematic = true;
        player.playerController = go.GetComponent<PlayerController>();
        // The red cubes are drawn between ticks too, so the server view does not stutter.
        player.visual = VisualSmoother.Create(player.rb, Color.red, () => timer / NetConfig.TickInterval);
        player.spawned = true;

        // The client picks its starting tick from this tick plus the round trip.
        Packet reply = new Packet();
        reply.Write("OnRequestSpawnPlayer");
        reply.Write(position);
        reply.Write(rotation);
        reply.Write(this.currentTick);
        reply.Write(clientTime);
        sendTcpData(id, reply);

        Debug.Log("[SERVER] player " + id + " (" + username + ") spawned in slot " + slot + " at tick " + this.currentTick);
    }

    public void OnClientInput(string id, Packet packet) {
        if (!this.players.TryGetValue(id, out ServerPlayer player)) return;

        uint firstTick = packet.ReadUint();
        int count = packet.ReadByte();
        for (int i = 0; i < count; i++) {
            player.receiveInput(Inputs.FromBits(firstTick + (uint)i, packet.ReadByte()), this.currentTick);
        }
    }

    public bool setEndPointUdp(string id, IPEndPoint endPoint) {
        if (!this.players.TryGetValue(id, out ServerPlayer player)) return false;
        player.endPointUdp = endPoint;
        return true;
    }

    void sendTcpData(string id, Packet packet) {
        if (!this.players.TryGetValue(id, out ServerPlayer player) || player.tcp == null) return;
        packet.WriteLength();
        player.tcp.sendData(packet);
    }

    void sendTcpDataToAll(string exceptClient, Packet packet) {
        packet.WriteLength();
        foreach (ServerPlayer player in this.players.Values) {
            if (player.id != exceptClient && player.tcp != null) player.tcp.sendData(packet);
        }
    }

    void sendUdpData(string id, Packet packet) {
        if (!this.players.TryGetValue(id, out ServerPlayer player) || player.endPointUdp == null) return;
        packet.WriteLength();
        this.udpListener.sendData(packet, player.endPointUdp);
    }

    void sendUdpDataToAll(Packet packet) {
        packet.WriteLength();
        foreach (ServerPlayer player in this.players.Values) {
            if (player.endPointUdp != null) this.udpListener.sendData(packet, player.endPointUdp);
        }
    }

    // May be called from a socket thread.
    public void disconnectPlayer(string id) {
        ThreadManager.ExecuteOnMainThread(() => removePlayer(id));
    }

    private void removePlayer(string id) {
        if (!this.players.TryGetValue(id, out ServerPlayer player)) return;

        player.disconnect();
        this.players.Remove(id);
        if (player.spawnSlot >= 0) this.spawnPointUsed[player.spawnSlot] = false;
        if (player.rb != null) Destroy(player.rb.gameObject);

        Packet packet = new Packet();
        packet.Write("OnDisconnectEnemy");
        packet.Write(id);
        sendTcpDataToAll(id, packet);

        Debug.Log("[SERVER] player " + id + " (" + player.username + ") disconnected (" + this.players.Count + " connected)");
    }

    void logMetrics() {
        float now = Time.realtimeSinceStartup;
        float elapsed = now - lastMetricsTime;
        if (elapsed < 1f) return;

        float t = now - metricsStartTime;
        int contacts = 0;
        foreach (var player in players.Values) {
            if (player.playerController == null) continue;
            contacts += player.playerController.playerContacts;
            player.playerController.playerContacts = 0;
        }

        Debug.Log("[METRIC] role=server t=" + NetConfig.F(t, "F1") + " tick=" + currentTick +
                  " tps=" + NetConfig.F(ticksSinceMetrics / elapsed, "F1") + " players=" + players.Count +
                  " active=" + players.Values.Count(p => p.active) + " contacts=" + (contacts / 2) +
                  " stacked=" + stackedTicks);
        stackedTicks = 0;

        foreach (var player in players.Values) {
            if (!player.spawned) continue;
            Debug.Log("[METRIC] role=server-player t=" + NetConfig.F(t, "F1") + " id=" + player.id +
                      " active=" + (player.active ? 1 : 0) + " ticks=" + player.ticksSimulated +
                      " missing=" + player.missingInputs + " late=" + player.lateInputs +
                      " buffered=" + player.bufferedInputs(currentTick));
            player.ticksSimulated = 0;
            player.missingInputs = 0;
            player.lateInputs = 0;
        }

        ticksSinceMetrics = 0;
        lastMetricsTime = now;
    }

    private void OnApplicationQuit() {
        foreach (ServerPlayer player in this.players.Values.ToList()) {
            player.disconnect();
        }
        this.players.Clear();
        this.tcpListener?.Stop();
        this.udpListener?.close();
    }
}
