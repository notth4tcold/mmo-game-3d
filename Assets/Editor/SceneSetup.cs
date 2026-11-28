using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// One-off scene edit, run in batch mode with the Editor closed:
//   Unity -batchmode -quit -projectPath . -executeMethod SceneSetup.AddServerIpField
public static class SceneSetup {
    private const string scenePath = "Assets/Scenes/SampleScene.unity";
    private const string fieldName = "ServerIpInput";

    public static void AddServerIpField() {
        var scene = EditorSceneManager.OpenScene(scenePath);

        if (GameObject.Find(fieldName) != null) {
            Debug.Log("[SETUP] " + fieldName + " already in " + scenePath);
            return;
        }

        var canvas = Object.FindObjectOfType<Canvas>();
        if (canvas == null) {
            Debug.LogError("[SETUP] no Canvas in " + scenePath);
            EditorApplication.Exit(1);
            return;
        }

        GameObject field = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
        field.name = fieldName;
        field.transform.SetParent(canvas.transform, false);

        // Same size as the Server / Client buttons (y = 203 and 163), right below them.
        var rect = (RectTransform)field.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, 123f);
        rect.sizeDelta = new Vector2(160f, 30f);

        var input = field.GetComponent<TMP_InputField>();
        input.text = NetConfig.LocalServerIp;
        input.characterLimit = 64;
        if (input.placeholder is TMP_Text placeholder) placeholder.text = "IP do servidor";
        if (input.textComponent != null) input.textComponent.alignment = TextAlignmentOptions.Center;

        field.AddComponent<ServerIpField>();

        EditorSceneManager.MarkSceneDirty(scene);
        bool saved = EditorSceneManager.SaveScene(scene);
        Debug.Log("[SETUP] added " + fieldName + " to " + scenePath + (saved ? "" : " (SAVE FAILED)"));
        if (!saved) EditorApplication.Exit(1);
    }
}
