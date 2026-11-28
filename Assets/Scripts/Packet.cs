using System.Collections.Generic;
using UnityEngine;
using System;
using System.Text;

public class Packet {
    private List<byte> buffer;
    private byte[] readableBuffer;
    private int readPos;

    public Packet() {
        buffer = new List<byte>();
        readPos = 0;
    }

    public Packet(byte[] data) {
        buffer = new List<byte>();
        readPos = 0;
        SetBytes(data);
    }

    public void SetBytes(byte[] data) {
        Write(data);
        readableBuffer = buffer.ToArray();
    }

    public void WriteLength() {
        buffer.InsertRange(0, BitConverter.GetBytes(buffer.Count));
    }

    public byte[] ToArray() {
        readableBuffer = buffer.ToArray();
        return readableBuffer;
    }

    public int Length() {
        return buffer.Count;
    }

    public int UnreadLength() {
        return Length() - readPos;
    }

    public void Reset(bool shouldReset = true) {
        if (shouldReset) {
            buffer.Clear();
            readableBuffer = null;
            readPos = 0;
        } else {
            readPos -= 4;
        }
    }

    public void Write(byte value) {
        buffer.Add(value);
    }

    public void Write(byte[] value) {
        buffer.AddRange(value);
    }

    public void Write(int value) {
        buffer.AddRange(BitConverter.GetBytes(value));
    }

    public void Write(float value) {
        buffer.AddRange(BitConverter.GetBytes(value));
    }

    public void Write(string value) {
        Write(value.Length);
        buffer.AddRange(Encoding.ASCII.GetBytes(value));
    }

    public void Write(uint value) {
        buffer.AddRange(BitConverter.GetBytes(value));
    }

    public void Write(Vector3 value) {
        Write(value.x);
        Write(value.y);
        Write(value.z);
    }

    public void Write(Quaternion value) {
        Write(value.x);
        Write(value.y);
        Write(value.z);
        Write(value.w);
    }

    public void Write(PlayerState playerState) {
        Write(playerState.id);
        Write(playerState.position);
        Write(playerState.rotation);
        Write(playerState.velocity);
        Write(playerState.angularVelocity);
        Write(playerState.inputBits);
    }

    public byte ReadByte(bool moveReadPos = true) {
        if (buffer.Count > readPos) {
            byte value = readableBuffer[readPos];
            if (moveReadPos) readPos += 1;
            return value;
        } else {
            throw new Exception("Could not read value of type 'byte'!");
        }
    }

    public byte[] ReadBytes(int length, bool moveReadPos = true) {
        if (buffer.Count > readPos) {
            byte[] value = buffer.GetRange(readPos, length).ToArray();
            if (moveReadPos) readPos += length;
            return value;
        } else {
            throw new Exception("Could not read value of type 'byte[]'!");
        }
    }

    public int ReadInt(bool moveReadPos = true) {
        if (buffer.Count > readPos) {
            int value = BitConverter.ToInt32(readableBuffer, readPos);
            if (moveReadPos) readPos += 4;
            return value;
        } else {
            throw new Exception("Could not read value of type 'int'!");
        }
    }

    public float ReadFloat(bool moveReadPos = true) {
        if (buffer.Count > readPos) {
            float value = BitConverter.ToSingle(readableBuffer, readPos);
            if (moveReadPos) readPos += 4;
            return value;
        } else {
            throw new Exception("Could not read value of type 'float'!");
        }
    }

    public string ReadString(bool moveReadPos = true) {
        try {
            int length = ReadInt();
            string value = Encoding.ASCII.GetString(readableBuffer, readPos, length);
            if (moveReadPos && value.Length > 0) readPos += length;
            return value;
        } catch {
            throw new Exception("Could not read value of type 'string'!");
        }
    }

    public uint ReadUint(bool moveReadPos = true) {
        if (buffer.Count > readPos) {
            uint value = BitConverter.ToUInt32(readableBuffer, readPos);
            if (moveReadPos) readPos += 4;
            return value;
        } else {
            throw new Exception("Could not read value of type 'uint'!");
        }
    }

    public Vector3 ReadVector3(bool moveReadPos = true) {
        return new Vector3(ReadFloat(moveReadPos), ReadFloat(moveReadPos), ReadFloat(moveReadPos));
    }

    public Quaternion ReadQuaternion(bool moveReadPos = true) {
        return new Quaternion(ReadFloat(moveReadPos), ReadFloat(moveReadPos), ReadFloat(moveReadPos), ReadFloat(moveReadPos));
    }

    public PlayerState ReadPlayerState() {
        return new PlayerState {
            id = ReadString(),
            position = ReadVector3(),
            rotation = ReadQuaternion(),
            velocity = ReadVector3(),
            angularVelocity = ReadVector3(),
            inputBits = ReadByte(),
        };
    }
}