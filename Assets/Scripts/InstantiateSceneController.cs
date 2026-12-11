using UnityEngine.SceneManagement;
using UnityEngine;

public class InstantiateSceneController : MonoBehaviour {
    public static InstantiateSceneController Instance;

    public GameObject client;
    public GameObject server;
    public PhysicsScene clientPhysicsScene;
    public PhysicsScene serverPhysicsScene;

    // Edited in the IP field under the buttons (ServerIpField); read by the Client when it starts.
    public static string serverIp = NetConfig.DefaultServerIp;
    private bool clientStarted;

    private void Awake() {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = NetConfig.GetInt("-fps", 120);

        if (Instance != null && Instance != this) {
            Destroy(this.gameObject);
            return;
        }

        Instance = this;
    }

    // Headless runs pick their role from the command line instead of the buttons:
    //   -server [-port N]
    //   -client [-ip A.B.C.D] [-port N] [-bot SEED] [-duration SECONDS]
    //   -fps N caps the frame rate (default 120), to test how the game looks on slower machines
    void Start() {
        if (Application.isBatchMode) Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);

        if (NetConfig.HasArg("-server")) OnServerInstance();
        if (NetConfig.HasArg("-client")) OnClientInstance();
    }

    public void OnServerInstance() {
        var serverScene = SceneManager.LoadScene("PhysicsTest", new LoadSceneParameters() { loadSceneMode = LoadSceneMode.Additive, localPhysicsMode = LocalPhysicsMode.Physics3D });
        serverPhysicsScene = serverScene.GetPhysicsScene();
        Instantiate(server, serverScene);
    }

    public void OnClientInstance() {
        if (clientStarted) return;
        clientStarted = true;
        var clientScene = SceneManager.LoadScene("PhysicsTest", new LoadSceneParameters() { loadSceneMode = LoadSceneMode.Additive, localPhysicsMode = LocalPhysicsMode.Physics3D });
        clientPhysicsScene = clientScene.GetPhysicsScene();
        Instantiate(client, clientScene);
    }
}
