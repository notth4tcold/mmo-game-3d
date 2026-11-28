using UnityEngine;

public class Inputs {
    public uint tick { get; private set; }

    public bool up { get; set; }
    public bool down { get; set; }
    public bool left { get; set; }
    public bool right { get; set; }
    public bool jump { get; set; }

    public Inputs() { }

    public Inputs(uint tick) {
        this.tick = tick;
    }

    public static Inputs FromKeyboard(uint tick) {
        return new Inputs(tick) {
            up = Input.GetKey(KeyCode.W),
            down = Input.GetKey(KeyCode.S),
            left = Input.GetKey(KeyCode.A),
            right = Input.GetKey(KeyCode.D),
            jump = Input.GetKey(KeyCode.Space),
        };
    }

    // One byte on the wire per input.
    public byte ToBits() {
        int bits = 0;
        if (up) bits |= 1;
        if (down) bits |= 2;
        if (left) bits |= 4;
        if (right) bits |= 8;
        if (jump) bits |= 16;
        return (byte)bits;
    }

    public static Inputs FromBits(uint tick, byte bits) {
        return new Inputs(tick) {
            up = (bits & 1) != 0,
            down = (bits & 2) != 0,
            left = (bits & 4) != 0,
            right = (bits & 8) != 0,
            jump = (bits & 16) != 0,
        };
    }

    public Inputs WithTick(uint newTick) {
        return FromBits(newTick, ToBits());
    }
}
