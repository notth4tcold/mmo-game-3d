using UnityEngine;

// Scripted inputs for automated tests (-bot <seed>). Holds a direction for a random
// stretch of ticks, often heading for the arena centre so bots collide with each other.
public class BotInput {
    private readonly System.Random rng;
    private uint segmentEndTick;
    private byte heldBits;
    private bool holdJump;

    private readonly bool pattern;

    public BotInput(int seed, bool pattern = false) {
        rng = new System.Random(seed);
        this.pattern = pattern;
    }

    // -botpattern: a fixed, slow sequence for videos, so each key press is easy to follow.
    private static readonly (float seconds, byte bits)[] demoPattern = {
        (1.5f, 8), (1.0f, 0), (1.5f, 4), (1.0f, 0), (1.0f, 1), (1.0f, 0), (1.0f, 2), (1.0f, 0), (1.5f, 16), (1.5f, 0),
    };

    public Inputs Next(uint tick, Vector3 position) {
        if (pattern) return Inputs.FromBits(tick, patternBits(tick));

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

    private static byte patternBits(uint tick) {
        float total = 0f;
        foreach (var step in demoPattern) total += step.seconds;
        float t = (tick * NetConfig.TickInterval) % total;
        foreach (var step in demoPattern) {
            if (t < step.seconds) return step.bits;
            t -= step.seconds;
        }
        return 0;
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
