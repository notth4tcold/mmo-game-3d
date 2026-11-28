using TMPro;
using UnityEngine;

// The "server IP" box on the start screen, under the Server / Client buttons.
// The Client connects to whatever is typed here when it starts.
[RequireComponent(typeof(TMP_InputField))]
public class ServerIpField : MonoBehaviour {
    void Start() {
        var input = GetComponent<TMP_InputField>();
        input.text = InstanciateSceneController.serverIp;
        input.onValueChanged.AddListener(value => InstanciateSceneController.serverIp = value.Trim());
    }
}
