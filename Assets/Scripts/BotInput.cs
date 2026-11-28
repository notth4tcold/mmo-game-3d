using UnityEngine;

// Scripted inputs for automated tests (-bot <seed>). Holds a direction for a random
// stretch of ticks, often heading for the arena centre so bots collide with each other.
public class BotInput {
    private readonly System.Random rng;
    private uint segmentEndTick;
    private byte heldBits;
    private bool holdJump;

    public BotInput(int seed) {
        rng = new System.Random(seed);
    }

    public Inputs Next(uint tick, Vector3 position) {
        if (tick >= segmentEndTick) {
            segmentEndTick = tick + (uint)rng.Next(40, 180);
            heldBits = rng.NextDouble() < 0.6 ? towardCentre(position) : (byte)rng.Next(0, 16);
            // Some stretches levitate (jump held), the rest only tap it now and then.
            holdJump = rng.NextDouble() < 0.25;
        }

        byte bits = heldBits;
        if (holdJump || rng.NextDouble() < 0.005) bits |= 16;
        return Inputs.FromBits(tick, bits);
    }

    private static byte towardCentre(Vector3 position) {
        var inputs = new Inputs {
            right = position.x < -0.5f,
            left = position.x > 0.5f,
            up = position.z < -0.5f,
            down = position.z > 0.5f,
        };
        return inputs.ToBits();
    }
}
