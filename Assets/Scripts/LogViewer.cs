using System.Collections.Generic;
using UnityEngine;

public class LogViewer : MonoBehaviour {
    public static LogViewer instance;

    uint size = 15;
    Queue<string> logQueue = new Queue<string>();

    private void Awake() {
        if (instance != null && instance != this) {
            Destroy(this.gameObject);
            return;
        }

        instance = this;
    }

    public void Log(string log) {
        logQueue.Enqueue(log);

        while (logQueue.Count > size)
            logQueue.Dequeue();
    }

    void OnGUI() {
        var style = new GUIStyle();
        style.normal.textColor = Color.black;

        GUILayout.BeginArea(new Rect(20, 0, Screen.width - 20, Screen.height));
        GUILayout.Label("\n" + string.Join("\n", logQueue.ToArray()), style);
        GUILayout.EndArea();

        if (Server.instance) {
            style.normal.textColor = Color.red;

            GUILayout.BeginArea(new Rect(Screen.width - 800, 0, 800, 800));
            GUILayout.Label("Server tick: " + Server.instance.currentTick, style);
            foreach (var player in Server.instance.players.Values) {
                if (player.spawned) {
                    GUILayout.Label("Player " + player.id + " (" + player.username + ") active: " + player.active +
                                    " buffered inputs: " + player.bufferedInputs(Server.instance.currentTick), style);
                }
            }
            GUILayout.EndArea();
        }

        if (Client.instance && !Client.instance.isReady) {
            style.normal.textColor = Color.black;
            GUILayout.BeginArea(new Rect(Screen.width / 2f - 250f, 80f, 500f, 40f));
            GUILayout.Label(Client.instance.status, style);
            GUILayout.EndArea();
        }

        if (!Client.instance || !Client.instance.isReady || Client.instance.tcp == null || Client.instance.udp == null) return;

        style.normal.textColor = Color.green;
        GUILayout.BeginArea(new Rect(Screen.width - 300, 0, 300, 300));

        GUILayout.Label("Fps: " + (1.0f / Time.deltaTime).ToString("F2"), style);
        GUILayout.Label("RTT: " + Client.instance.rttMs.ToString("F1") + " ms", style);
        GUILayout.Label("Input lead: " + Client.instance.leadAverage.ToString("F1") + " ticks (target " + Client.instance.targetLead.ToString("F1") + ")", style);

        Client.instance.tcp.updateThroughput();
        GUILayout.Label("Tcp Bytes Enviados: " + Client.instance.tcp.totalBytesSent.ToString("F2") + " (" + (Client.instance.tcp.bytesUploadRate / 1024).ToString("F2") + " KB/s)", style);
        GUILayout.Label("Tcp Bytes Recebidos: " + Client.instance.tcp.totalBytesReceived.ToString("F2") + " (" + (Client.instance.tcp.bytesDownloadRate / 1024).ToString("F2") + " KB/s)", style);
        GUILayout.Label("Tcp Pacotes Enviados: " + Client.instance.tcp.totalPacketsSent + " (" + Client.instance.tcp.packetsUploadRate.ToString("F2") + " P/S)", style);
        GUILayout.Label("Tcp Pacotes Recebidos: " + Client.instance.tcp.totalPacketsReceived + " (" + Client.instance.tcp.packetsDownloadRate.ToString("F2") + " P/S)", style);

        Client.instance.udp.updateThroughput();
        GUILayout.Label("Udp Bytes Enviados: " + Client.instance.udp.totalBytesSent.ToString("F2") + " (" + (Client.instance.udp.bytesUploadRate / 1024).ToString("F2") + " KB/s)", style);
        GUILayout.Label("Udp Bytes Recebidos: " + Client.instance.udp.totalBytesReceived.ToString("F2") + " (" + (Client.instance.udp.bytesDownloadRate / 1024).ToString("F2") + " KB/s)", style);
        GUILayout.Label("Udp Pacotes Enviados: " + Client.instance.udp.totalPacketsSent + " (" + Client.instance.udp.packetsUploadRate.ToString("F2") + " P/S)", style);
        GUILayout.Label("Udp Pacotes Recebidos: " + Client.instance.udp.totalPacketsReceived + " (" + Client.instance.udp.packetsDownloadRate.ToString("F2") + " P/S)", style);
        GUILayout.Label("Estados do servidor perdidos: " + Client.instance.statePacketLossPercent.ToString("F2") + "%", style);
        GUILayout.Label("Tick Rate: " + Client.instance.tickRateCheck.ToString("F2") + "/s", style);

        GUILayout.EndArea();
    }
}
