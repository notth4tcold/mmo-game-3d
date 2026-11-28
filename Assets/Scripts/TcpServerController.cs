using UnityEngine;
using System.Net.Sockets;
using System.Reflection;

public class TcpServerController {
    private int dataBufferSize = 4096;
    private TcpClient socket;
    private NetworkStream stream;
    private byte[] recieveBuffer;
    private Packet receiveData;
    private string id;

    public TcpServerController(TcpClient socket, string id) {
        this.socket = socket;
        this.id = id;
    }

    public void connect() {
        socket.ReceiveBufferSize = dataBufferSize;
        socket.SendBufferSize = dataBufferSize;

        stream = socket.GetStream();

        receiveData = new Packet();
        recieveBuffer = new byte[dataBufferSize];

        stream.BeginRead(recieveBuffer, 0, dataBufferSize, receiveCallback, null);
    }

    private void receiveCallback(System.IAsyncResult result) {
        try {
            int byteLenght = stream.EndRead(result);

            if (byteLenght <= 0) {
                Debug.Log("Disconnecting client tcp... DATA LENGHT < 4");
                Server.instance.disconnectPlayer(id);
                return;
            }

            byte[] data = new byte[byteLenght];
            System.Array.Copy(recieveBuffer, data, byteLenght);
            receiveData.Reset(handleData(data));

            stream.BeginRead(recieveBuffer, 0, dataBufferSize, receiveCallback, null);
        } catch (System.ObjectDisposedException) {
            // Socket closed by disconnect().
        } catch (System.Exception e) {
            Debug.Log("Disconnecting client tcp... " + e.Message);
            Server.instance.disconnectPlayer(id);
        }
    }

    private bool handleData(byte[] data) {
        int packetLenght = 0;

        receiveData.SetBytes(data);

        if (receiveData.UnreadLength() >= 4) {
            packetLenght = receiveData.ReadInt();
            if (packetLenght <= 0) return true;
        }

        while (packetLenght > 0 && packetLenght <= receiveData.UnreadLength()) {
            byte[] packetBytes = receiveData.ReadBytes(packetLenght);
            Packet packet = new Packet(packetBytes);

            string method = packet.ReadString();

            // Socket thread: hand the message to the main thread, which owns game state.
            ThreadManager.ExecuteOnMainThread(() => {
                if (Server.instance == null) return;
                MethodInfo theMethod = Server.instance.GetType().GetMethod(method);
                if (theMethod == null) { Debug.LogWarning("Unknown tcp message " + method); return; }
                theMethod.Invoke(Server.instance, new object[] { packet });
            });

            packetLenght = 0;

            if (receiveData.UnreadLength() >= 4) {
                packetLenght = receiveData.ReadInt();
                if (packetLenght <= 0) return true;
            }
        }

        return packetLenght <= 1;
    }

    public void sendData(Packet packet) {
        try {
            if (socket == null) return;
            stream.BeginWrite(packet.ToArray(), 0, packet.Length(), null, null);
        } catch {
            Debug.Log("Err. sending tcp to client!");
        }
    }

    public void disconnect() {
        socket?.Close();
        stream = null;
        receiveData = null;
        recieveBuffer = null;
        socket = null;
    }
}
