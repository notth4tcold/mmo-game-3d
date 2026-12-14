using UnityEngine;

public class PlayerState {
    public string id { get; set; }

    public Vector3 position { get; set; }
    public Vector3 velocity { get; set; }
    public Vector3 angularVelocity { get; set; }
    public Quaternion rotation { get; set; }

    // Server -> client only: the input the server last applied to this player, so
    // clients can predict remote players with it (Rocket League approach).
    public byte inputBits { get; set; }

    public PlayerState() { }

    public PlayerState(string id, Rigidbody rb) {
        this.id = id;
        this.position = rb.position;
        this.rotation = rb.rotation;
        this.velocity = rb.linearVelocity;
        this.angularVelocity = rb.angularVelocity;
    }
}
