using UnityEngine;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System;
using System.Collections.Generic;

public class UdpClientController {
    private IPEndPoint endPoint;
    private UdpClient socket;
    private string ip;
    private int port;

    public float oneWayDelaySeconds { get; }
    private readonly Queue<(double due, byte[] data)> delayedSends = new Queue<(double, byte[])>();
    private readonly Queue<(double due, string method, Packet packet)> delayedReceives = new Queue<(double, string, Packet)>();

    public long totalBytesSent { get; private set; }
    public long totalBytesReceived { get; private set; }
    public double bytesUploadRate { get; private set; }
    public double bytesDownloadRate { get; private set; }

    public int totalPacketsSent { get; private set; }
    public int totalPacketsReceived { get; private set; }
    public double packetsUploadRate { get; private set; }
    public double packetsDownloadRate { get; private set; }

    //AUX VAR TO CONTROL BYTES/PACKETS DATA
    private long lastBytesSent = 0;
    private long lastBytesReceived = 0;
    public int packetsSent { get; private set; }
    public int packetsReceived { get; private set; }
    private DateTime lastCheck;

    public UdpClientController(UdpClient socket, string ip, int port, int roundTripLagMs = 0) {
        this.socket = socket;
        this.port = port;
        this.ip = ip;
        this.endPoint = new IPEndPoint(IPAddress.Parse(ip), port);
        this.lastCheck = DateTime.Now;
        oneWayDelaySeconds = Mathf.Max(0, roundTripLagMs) / 2000f;
    }

    public void connect() {
        socket.Connect(endPoint);
        socket.BeginReceive(receiveCallback, null);
    }

    private void receiveCallback(System.IAsyncResult result) {
        UdpClient receivingSocket = socket;
        if (receivingSocket == null) return;

        try {
            IPEndPoint sender = null;
            byte[] data = receivingSocket.EndReceive(result, ref sender);
            receivingSocket.BeginReceive(receiveCallback, null);
            if (data.Length < 4) {
                Debug.Log("Err. receiving udp data! DATA LENGTH < 4");
                return;
            }

            handleData(data);
        } catch (ObjectDisposedException) {
            // Socket closed by disconnect().
        } catch (System.Exception e) {
            Debug.Log("Err. receiving udp data! " + e.Message);
            ThreadManager.ExecuteOnMainThread(() => {
                if (socket != null) Client.instance?.disconnect();
            });
        }
    }

    private void handleData(byte[] data) {
        Packet packet = new Packet(data);
        totalBytesReceived += data.Length;
        totalPacketsReceived++;
        packetsReceived++;

        int id = packet.ReadInt(); //só para remover o id do pacote
        string method = packet.ReadString();

        // Network callbacks run on a socket thread; game state is only touched on the main thread.
        ThreadManager.ExecuteOnMainThread(() => {
            if (socket == null) return;
            if (oneWayDelaySeconds > 0f) {
                delayedReceives.Enqueue((Time.realtimeSinceStartupAsDouble + oneWayDelaySeconds, method, packet));
            } else {
                dispatchPacket(method, packet);
            }
        });
    }

    private void dispatchPacket(string method, Packet packet) {
        if (Client.instance == null) return;
        MethodInfo theMethod = Client.instance.GetType().GetMethod(method);
        if (theMethod == null) { Debug.LogWarning("Unknown udp message " + method); return; }
        theMethod.Invoke(Client.instance, new object[] { packet });
    }

    public void sendData(Packet packet) {
        if (socket == null) return;
        byte[] data = packet.ToArray();
        if (oneWayDelaySeconds > 0f) {
            delayedSends.Enqueue((Time.realtimeSinceStartupAsDouble + oneWayDelaySeconds, data));
        } else {
            sendDatagram(data);
        }
    }

    private void sendDatagram(byte[] data) {
        try {
            socket.BeginSend(data, data.Length, null, null);
            totalBytesSent += data.Length;
            totalPacketsSent++;
            packetsSent++;
        } catch {
            Debug.Log("Err. sending udp to server!");
        }
    }

    // Both queues are processed on the main thread, using real time rather than simulation ticks.
    public void updateLag() {
        if (oneWayDelaySeconds == 0f) return;
        double now = Time.realtimeSinceStartupAsDouble;
        while (delayedSends.Count > 0 && delayedSends.Peek().due <= now) {
            sendDatagram(delayedSends.Dequeue().data);
        }
        while (delayedReceives.Count > 0 && delayedReceives.Peek().due <= now) {
            var incoming = delayedReceives.Dequeue();
            dispatchPacket(incoming.method, incoming.packet);
        }
    }

    public void updateThroughput() {
        var now = DateTime.Now;
        var timeDiff = (now - lastCheck).TotalSeconds;

        if (timeDiff < 1) return;

        bytesUploadRate = (totalBytesSent - lastBytesSent) / timeDiff;
        bytesDownloadRate = (totalBytesReceived - lastBytesReceived) / timeDiff;
        packetsUploadRate = packetsSent / timeDiff;
        packetsDownloadRate = packetsReceived / timeDiff;

        lastBytesSent = totalBytesSent;
        lastBytesReceived = totalBytesReceived;
        packetsSent = 0;
        packetsReceived = 0;
        lastCheck = now;
    }

    public void disconnect() {
        socket?.Close();
        endPoint = null;
        socket = null;
        delayedSends.Clear();
        delayedReceives.Clear();
        totalBytesSent = 0;
        totalBytesReceived = 0;
        totalPacketsSent = 0;
        totalPacketsReceived = 0;
        packetsSent = 0;
        packetsReceived = 0;
    }
}
