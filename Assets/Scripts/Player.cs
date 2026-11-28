using UnityEngine;

public class Player {
    public string id { get; private set; }
    public string username { get; set; }

    public Rigidbody rb { get; set; }
    public PlayerController playerController { get; set; }
    public VisualSmoother visual { get; set; }

    // Remote players are predicted with the last input the server applied to them.
    public Inputs lastInputs { get; set; } = new Inputs();

    public Player(string id) {
        this.id = id;
    }
}
