using System.Collections.Generic;

// One authoritative state packet as received by a client.
public class ServerState {
    // State at the START of this tick: the server has applied inputs up to tick - 1.
    public uint tick;
    public readonly List<PlayerState> players = new List<PlayerState>();
    // Highest input tick the server has received from each client.
    public readonly Dictionary<string, uint> acks = new Dictionary<string, uint>();

    public PlayerState find(string id) {
        foreach (var state in players) {
            if (state.id == id) return state;
        }
        return null;
    }
}
