using System;
using System.Globalization;

// Shared simulation/network constants and command line helpers.
public static class NetConfig {
    // Both sides simulate at this fixed rate. Tick numbers are the shared timeline.
    public const float TickRate = 120f;
    public const float TickInterval = 1f / TickRate;

    // Ring buffers indexed by tick % BufferSize (~8.5 s of history at 120 Hz).
    public const int BufferSize = 1024;

    public const int DefaultPort = 8888;

    // Pre-filled in the start screen's IP field (or -ip on the command line).
    // Friends type the server's public IP there; on the server machine keep this,
    // because the router does not loop the public IP back to itself.
    public const string LocalServerIp = "127.0.0.1";

    public static string DefaultServerIp => GetArg("-ip", LocalServerIp);

    // Each input packet carries every unacknowledged input, capped at this many.
    public const int MaxRedundantInputs = 64;

    // A predicted position further than this from the server's is a misprediction.
    public const float PositionTolerance = 0.01f;
    public const float RotationToleranceDegrees = 1f;

    // Frame time is clamped so a hitch cannot queue an unbounded number of ticks.
    public const float MaxFrameTime = 0.25f;

    public static int Port => GetInt("-port", DefaultPort);

    // Cap the simulated round trip at half the tick history to leave room for real latency.
    private const int MaxSimulatedLagMs = (int)(BufferSize * TickInterval * 1000f / 2f);
    public static int SimulatedLagMs => Math.Clamp(GetInt("-lag", 0), 0, MaxSimulatedLagMs);

    // Demonstration modes (command line only) that switch a technique OFF so its
    // effect can be seen. The normal game uses none of them.
    //   -noprediction      draw only what the server sends; input shows up after a round trip
    //   -noreconciliation  predict but never correct; client and server drift apart
    //   -interpolation     draw other players in the past (entity interpolation)
    public static readonly bool NoPrediction = HasArg("-noprediction");
    public static readonly bool NoReconciliation = HasArg("-noreconciliation");
    public static readonly bool Interpolation = HasArg("-interpolation");

    // Entity interpolation renders remote players this far behind the newest server state.
    public const int InterpolationDelayTicks = 12; // 100 ms

    public static string DemoModeName {
        get {
            if (NoPrediction) return "SEM PREDICTION";
            if (NoReconciliation) return "SEM RECONCILIATION";
            if (Interpolation) return "COM ENTITY INTERPOLATION";
            return null;
        }
    }

    public static bool HasArg(string name) {
        foreach (string arg in Environment.GetCommandLineArgs()) {
            if (arg == name) return true;
        }
        return false;
    }

    public static string GetArg(string name, string fallback = null) {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) {
            if (args[i] == name) return args[i + 1];
        }
        return fallback;
    }

    public static int GetInt(string name, int fallback) {
        string value = GetArg(name);
        return value != null && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : fallback;
    }

    public static float GetFloat(string name, float fallback) {
        string value = GetArg(name);
        return value != null && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) ? result : fallback;
    }

    public static string F(float value, string format = "F2") {
        return value.ToString(format, CultureInfo.InvariantCulture);
    }
}
