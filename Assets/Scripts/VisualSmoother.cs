using UnityEngine;
using UnityEngine.SceneManagement;

// Draws a player apart from its physics body. A correction moves the body at once,
// while the drawn cube keeps an error offset that decays over a few frames
// (codersblock / Gaffer "State Synchronization" visual smoothing).
public class VisualSmoother : MonoBehaviour {
    private const float snapDistance = 2f;

    private Rigidbody target;
    private Vector3 errorOffset;
    private Quaternion rotationError = Quaternion.identity;
    private Vector3 renderPositionBeforeCorrection;
    private Quaternion renderRotationBeforeCorrection;

    public float currentError => errorOffset.magnitude;

    public static VisualSmoother Create(Rigidbody target, Color color) {
        var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        DestroyImmediate(visual.GetComponent<Collider>());
        visual.name = target.name + " (visual)";
        SceneManager.MoveGameObjectToScene(visual, target.gameObject.scene);
        visual.GetComponent<Renderer>().material.color = color;

        target.GetComponent<Renderer>().enabled = false;

        var smoother = visual.AddComponent<VisualSmoother>();
        smoother.target = target;
        visual.transform.SetPositionAndRotation(target.position, target.rotation);
        return smoother;
    }

    public void BeginCorrection() {
        renderPositionBeforeCorrection = target.position + errorOffset;
        renderRotationBeforeCorrection = rotationError * target.rotation;
    }

    public void EndCorrection() {
        errorOffset = renderPositionBeforeCorrection - target.position;
        rotationError = renderRotationBeforeCorrection * Quaternion.Inverse(target.rotation);
        if (errorOffset.magnitude > snapDistance) {
            errorOffset = Vector3.zero;
            rotationError = Quaternion.identity;
        }
    }

    void LateUpdate() {
        if (target == null) {
            Destroy(gameObject);
            return;
        }

        // Large errors close faster than small ones; scaled so the rate is per 1/60 s.
        float decay = errorOffset.sqrMagnitude > 0.25f ? 0.85f : 0.95f;
        errorOffset *= Mathf.Pow(decay, Time.deltaTime * 60f);
        if (errorOffset.sqrMagnitude < 1e-8f) errorOffset = Vector3.zero;

        // Codersblock: slerp the rotation error toward identity (0.1 per 1/60 s).
        float rotationBlend = 1f - Mathf.Pow(0.9f, Time.deltaTime * 60f);
        rotationError = Quaternion.Slerp(rotationError, Quaternion.identity, rotationBlend);

        transform.SetPositionAndRotation(target.position + errorOffset, rotationError * target.rotation);
    }
}
