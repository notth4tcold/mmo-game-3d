using System;
using UnityEngine;
using UnityEngine.SceneManagement;

// Draws a player apart from its physics body.
//
// 1. Render interpolation (Gaffer "Fix Your Timestep"): physics runs at 120 Hz and
//    the screen at whatever rate it can, so each frame draws the body between its
//    state before and after the last tick, by how far the clock is into the next tick.
//    Without it a frame shows 1, 2 or 3 ticks of motion and the cube stutters.
//
// 2. Error smoothing (codersblock / Gaffer "State Synchronization"): a correction
//    moves the body at once, while the drawn cube keeps the difference as an offset
//    that shrinks over the next frames, never faster than a cube can move.
public class VisualSmoother : MonoBehaviour {
    // Past this the cube is teleported; a gap this big is not worth sliding across.
    private const float snapDistance = 4f;
    // How fast an error is closed: exponential, but capped so it never looks like a jump.
    private const float errorHalfLife = 0.1f;
    private const float maxCorrectionSpeed = 4f;

    private Rigidbody target;
    private Func<float> interpolationAlpha;

    private Vector3 previousPosition;
    private Quaternion previousRotation = Quaternion.identity;

    private Vector3 errorOffset;
    private Quaternion rotationError = Quaternion.identity;
    private Vector3 renderPositionBeforeCorrection;
    private Quaternion renderRotationBeforeCorrection;

    public float currentError => errorOffset.magnitude;

    // Test metric: frames where the drawn cube's velocity changed abruptly
    // (a visible pop), and teleports. Read and reset by the Client every second.
    // A head-on hit between two cubes changes velocity by up to ~10 m/s in a tick.
    private const float maxVelocityChange = 15f;
    public int jumps, snaps;
    private Vector3 lastDrawnPosition;
    private bool hasDrawn, hasVelocity;
    private Vector3 lastDrawnVelocity;

    // alpha: how far (0..1) the owner's clock is into the next tick.
    public static VisualSmoother Create(Rigidbody target, Color color, Func<float> alpha) {
        var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        DestroyImmediate(visual.GetComponent<Collider>());
        visual.name = target.name + " (visual)";
        SceneManager.MoveGameObjectToScene(visual, target.gameObject.scene);
        visual.GetComponent<Renderer>().material.color = color;

        target.GetComponent<Renderer>().enabled = false;

        var smoother = visual.AddComponent<VisualSmoother>();
        smoother.target = target;
        smoother.interpolationAlpha = alpha;
        smoother.ResetInterpolation();
        visual.transform.SetPositionAndRotation(target.position, target.rotation);
        return smoother;
    }

    // Called right before each physics step with the body's state at the start of the tick.
    public void BeforeTick() {
        previousPosition = target.position;
        previousRotation = target.rotation;
    }

    // After the body was placed directly (spawn, snap to the server): nothing to interpolate from.
    public void ResetInterpolation() {
        previousPosition = target.position;
        previousRotation = target.rotation;
    }

    private float alpha => interpolationAlpha != null ? Mathf.Clamp01(interpolationAlpha()) : 1f;
    private Vector3 interpolatedPosition => Vector3.Lerp(previousPosition, target.position, alpha);
    private Quaternion interpolatedRotation => Quaternion.Slerp(previousRotation, target.rotation, alpha);

    public void BeginCorrection() {
        renderPositionBeforeCorrection = interpolatedPosition + errorOffset;
        renderRotationBeforeCorrection = rotationError * interpolatedRotation;
    }

    // The drawn cube stays where it was; the difference becomes the error to smooth out.
    public void EndCorrection() {
        errorOffset = renderPositionBeforeCorrection - interpolatedPosition;
        rotationError = renderRotationBeforeCorrection * Quaternion.Inverse(interpolatedRotation);
        if (errorOffset.magnitude > snapDistance) {
            snaps++;
            errorOffset = Vector3.zero;
            rotationError = Quaternion.identity;
        }
    }

    void LateUpdate() {
        if (target == null) {
            Destroy(gameObject);
            return;
        }

        float dt = Time.deltaTime;
        float error = errorOffset.magnitude;
        if (error > 1e-4f) {
            float closed = Mathf.Min(error * (1f - Mathf.Pow(0.5f, dt / errorHalfLife)), maxCorrectionSpeed * dt);
            errorOffset *= (error - closed) / error;
        } else {
            errorOffset = Vector3.zero;
        }

        float rotationBlend = 1f - Mathf.Pow(0.5f, dt / errorHalfLife);
        rotationError = Quaternion.Slerp(rotationError, Quaternion.identity, rotationBlend);

        Vector3 drawn = interpolatedPosition + errorOffset;
        // A pop is a sudden change of the drawn velocity (smooth fast motion is fine).
        if (hasDrawn && dt > 0f) {
            Vector3 velocity = (drawn - lastDrawnPosition) / dt;
            if (hasVelocity && (velocity - lastDrawnVelocity).magnitude > maxVelocityChange) jumps++;
            lastDrawnVelocity = velocity;
            hasVelocity = true;
        }
        lastDrawnPosition = drawn;
        hasDrawn = true;

        transform.SetPositionAndRotation(drawn, rotationError * interpolatedRotation);
    }
}
