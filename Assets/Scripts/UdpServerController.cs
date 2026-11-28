using UnityEngine;
using System.Net;
using System.Net.Sockets;
using System.Reflection;

public class UdpServerController {
    UdpClient udpListener;

    public UdpServerController(UdpClient udpListener) {
        this.udpListener = udpListener;
    }

    public void connect() {
        udpListener.BeginReceive(udpReceiveCallback, null);
    }

    private void udpReceiveCallback(System.IAsyncResult result) {
        try {
            IPEndPoint clientEndPoint = new IPEndPoint(IPAddress.Any, 0);
            byte[] data = udpListener.EndReceive(result, ref clientEndPoint);
            udpListener.BeginReceive(udpReceiveCallback, null);

            if (data.Length < 4) {
                Debug.Log("Err. receiving udp data! DATA LENGHT < 4");
                return;
            }

            handleData(data, clientEndPoint);
        } catch (System.ObjectDisposedException) {
            // Listener closed on shutdown.
        } catch (System.Exception e) {
            // A client that went away can make the next receive fail; keep listening.
            Debug.Log("Err. receiving udp data! " + e.Message);
            try { udpListener.BeginReceive(udpReceiveCallback, null); } catch (System.ObjectDisposedException) { }
        }
    }

    public void handleData(byte[] data, IPEndPoint clientEndPoint) {
        Packet packet = new Packet(data);

        int i = packet.ReadInt(); //só para remover o id do pacote
        string method = packet.ReadString();
        string id = packet.ReadString();

        // Socket thread: hand the message to the main thread, which owns game state.
        ThreadManager.ExecuteOnMainThread(() => {
            if (Server.instance == null || !Server.instance.setEndPointUdp(id, clientEndPoint)) return;
            MethodInfo theMethod = Server.instance.GetType().GetMethod(method);
            if (theMethod == null) { Debug.LogWarning("Unknown udp message " + method); return; }
            theMethod.Invoke(Server.instance, new object[] { id, packet });
        });
    }

    public void close() {
        udpListener.Close();
    }

    public void sendData(Packet packet, IPEndPoint endPoint) {
        try {
            if (endPoint == null) return;
            udpListener.BeginSend(packet.ToArray(), packet.Length(), endPoint, null, null);
        } catch {
            Debug.Log("Err. sending udp to client!");
        }
    }
}
