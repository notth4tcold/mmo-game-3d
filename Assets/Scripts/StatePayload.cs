using System.Collections.Generic;

// Client-side snapshot of every body at the START of a tick (before that tick's input).
public class StatePayload {
    public uint tick { get; private set; }
    public Dictionary<string, PlayerState> playerstates = new Dictionary<string, PlayerState>();

    public StatePayload() { }

    public StatePayload(uint tick) {
        this.tick = tick;
    }

    public StatePayload(uint tick, Dictionary<string, Player> players) {
        this.tick = tick;

        foreach (var player in players.Values) {
            if (player.rb == null) continue;
            playerstates[player.id] = new PlayerState(player.id, player.rb);
        }
    }
}
