using UnityEngine;

public class PlayerController : MonoBehaviour {
    private Rigidbody rb;
    private const float maxSpeed = 5f;
    private const float moveSpeed = 2.5f;
    // Holding jump pushes the cube up until it reaches this height (the floor is at
    // y = -5, so about 2.5 m above a resting cube), where it hovers and bobs.
    private const float levitateHeight = -2f;

    void Awake() {
        rb = GetComponent<Rigidbody>();
        rb.constraints = RigidbodyConstraints.None;
        rb.interpolation = RigidbodyInterpolation.None;
        // A rewind restores position, rotation, and velocities, but not the body's sleep state.
        // Disable automatic sleeping so replaying a tick doesn't depend on whether the body was asleep.
        rb.sleepThreshold = 0f;
    }

    public void movePlayer(Inputs inputs) {
        if (inputs == null || rb == null || rb.isKinematic) return;
        if (rb.linearVelocity.z <= maxSpeed && inputs.up) rb.AddForce(Vector3.forward * moveSpeed, ForceMode.VelocityChange);
        if (rb.linearVelocity.z >= -maxSpeed && inputs.down) rb.AddForce(Vector3.back * moveSpeed, ForceMode.VelocityChange);
        if (rb.linearVelocity.x >= -maxSpeed && inputs.left) rb.AddForce(Vector3.left * moveSpeed, ForceMode.VelocityChange);
        if (rb.linearVelocity.x <= maxSpeed && inputs.right) rb.AddForce(Vector3.right * moveSpeed, ForceMode.VelocityChange);

        // Levitate while jump is held: lift every tick below the target height.
        if (inputs.jump && rb.position.y <= levitateHeight && rb.linearVelocity.y <= maxSpeed && rb.linearVelocity.y >= -maxSpeed) {
            rb.AddForce(Vector3.up * moveSpeed, ForceMode.VelocityChange);
        }
    }
}
