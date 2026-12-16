using System;

namespace Orbit;

// The memory guard's side of the app (Sys/MemoryGuard.cs; Erik 12-16): the commit limit read every 2 s while SteamVR runs (General >
// Alerts' Memory, on unless the config says false); the list of what uses the most while memory is low or the memory view is open
// (its own thread). The card: once when it gets low, once more when it gets critical (with a buzz), and again every CardAgain while it
// stays critical - only with the headset on; armed again once it is back to ok. The card waits up to TopWait for the list, so it can say
// what to close.
public sealed partial class OrbitApp
{
    readonly MemoryGuard _memory = new();
    MemLevel _memCarded;
    double _memCardAt = double.NegativeInfinity;
    const double CardAgain = 300, TopWait = 2.5;

    void UpdateMemory(double now, bool awake, AlertsConfig a)
    {
        if (!a.MemoryOn || !_vr.Connected) { _data.Memory = null; return; }
        _memory.Sample(now);
        _data.Memory = _memory;
        var level = _memory.Level;
        if (level != MemLevel.Ok || now - (_wrist?.MemoryViewAt ?? double.NegativeInfinity) < 1.5) _memory.WantTop(now);
        if (level == MemLevel.Ok) { _memCarded = MemLevel.Ok; return; }
        bool rise = level > _memCarded, again = level == MemLevel.Critical && now - _memCardAt >= CardAgain;
        if (!(rise || again) || !awake) return;
        if (_memory.TopAt < _memory.LevelSince && now - _memory.LevelSince < TopWait) return;      // (the list is on its way)
        _notifyIn.Incoming.Enqueue(Alerts.MemoryCard(level, _memory.FreeGB, _memory.LimitGB, _memory.Top));
        AlertBuzz(WatchHand);
        (_memCarded, _memCardAt) = (level, now);
        Log.Info($"alert: memory {level}: {_memory.FreeGB:0.0} GB of {_memory.LimitGB:0.0} GB left; the most: {MemoryGuard.Biggest(_memory.Top, 3) ?? "-"}");
    }
}
