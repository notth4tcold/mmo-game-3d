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

        drawDemoOverlay();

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

    // Demo mode title and the keys being held, to compare a key press with the cube's motion.
    void drawDemoOverlay() {
        string mode = NetConfig.DemoModeName;
        if (mode != null) {
            var title = new GUIStyle { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            title.normal.textColor = Color.white;
            var shadow = new GUIStyle(title);
            shadow.normal.textColor = Color.black;
            var rect = new Rect(0, Screen.height - 70, Screen.width, 50);
            GUI.Label(new Rect(rect.x + 2, rect.y + 2, rect.width, rect.height), mode, shadow);
            GUI.Label(rect, mode, title);
        }

        Inputs keys = Client.instance.lastLocalInputs;
        if (keys == null) return;
        drawKey(new Rect(70, Screen.height - 140, 50, 50), "W", keys.up);
        drawKey(new Rect(15, Screen.height - 85, 50, 50), "A", keys.left);
        drawKey(new Rect(70, Screen.height - 85, 50, 50), "S", keys.down);
        drawKey(new Rect(125, Screen.height - 85, 50, 50), "D", keys.right);
        drawKey(new Rect(185, Screen.height - 85, 110, 50), "ESPAÇO", keys.jump);
    }

    static Texture2D keyOn, keyOff;

    static void drawKey(Rect rect, string label, bool pressed) {
        if (keyOn == null) {
            keyOn = solid(new Color(1f, 0.85f, 0.1f, 0.95f));
            keyOff = solid(new Color(0f, 0f, 0f, 0.35f));
        }
        GUI.DrawTexture(rect, pressed ? keyOn : keyOff);
        var style = new GUIStyle { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        style.normal.textColor = pressed ? Color.black : Color.white;
        GUI.Label(rect, label, style);
    }

    static Texture2D solid(Color color) {
        var texture = new Texture2D(1, 1);
        texture.SetPixel(0, 0, color);
        texture.Apply();
        return texture;
    }
}
