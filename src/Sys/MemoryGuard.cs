using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Orbit;

public enum MemLevel { Ok, Low, Critical }

// The memory guard (Erik 12-16, "Memóriaőr"): Windows' commit limit - the RAM and the page file together - is what ran out on 11-07 and
// 11-12, and then every program that asked for more crashed at once (VRChat, SteamVR's parts, Unity). What is left of it is read every
// 2 s (GlobalMemoryStatusEx: nothing made); under LowAt it is low, under CritAt critical (each eased off EaseGB above its line, so a
// reading wobbling on the line is not a card each time). OrbitApp's alert shows the card (Sys/Alerts.cs MemoryCard); the memory widget
// turns amber / red and shows what is left; the smart stack shows it at once.
// What uses the most (Top): Windows' own list of processes (one call, no process opened), by name, summed (Chrome's many as one) - on a
// worker of its own, every 5 s while it is wanted (low, or the memory view open); the watch only reads the finished list.
public sealed class MemoryGuard
{
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    public const double Every = 2, TopEvery = 5;
    public const float LowFrac = 0.10f, CritFrac = 0.04f, LowMinGB = 6, CritMinGB = 2.5f, EaseGB = 2;
    const float GB = 1073741824f;

    public float LimitGB = -1, FreeGB = -1;            // the commit limit, what is left of it (-1: not read)
    public float UsedGB => LimitGB < 0 ? -1 : LimitGB - FreeGB;
    public MemLevel Level;
    public double LevelSince = double.NegativeInfinity;
    public int Version;                                // moves when the level or the list changes (the watch draws again)
    public bool Fake;                                  // --snapshot: made-up readings (Judge, SetTop); nothing read, no worker
    double _next;

    // the lines for a commit limit: low under 10 % of it (at least 6 GB), critical under 4 % (at least 2.5 GB)
    public static float LowAt(float limit) => MathF.Max(LowMinGB, limit * LowFrac);
    public static float CritAt(float limit) => MathF.Max(CritMinGB, limit * CritFrac);

    public void Sample(double now)
    {
        if (Fake || now < _next) return;
        _next = now + Every;
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref m) && m.ullTotalPageFile > 0) Judge(now, m.ullAvailPageFile / GB, m.ullTotalPageFile / GB);
    }

    // a reading: the level it means (the lines eased: back to ok only EaseGB over the low line, from critical to low 1 GB over its line)
    public void Judge(double now, float free, float limit)
    {
        (FreeGB, LimitGB) = (free, limit);
        float low = LowAt(limit), crit = CritAt(limit);
        var l = free < crit ? MemLevel.Critical
            : Level == MemLevel.Critical && free < crit + 1 ? MemLevel.Critical
            : free < low ? MemLevel.Low
            : Level != MemLevel.Ok && free < low + EaseGB ? MemLevel.Low
            : MemLevel.Ok;
        if (l == Level) return;
        Log.Info($"memory: {l} - {free:0.0} GB of the {limit:0.0} GB commit limit left (low under {low:0.0}, critical under {crit:0.0})");
        (Level, LevelSince) = (l, now);
        Version++;
    }

    // ---- what uses the most ----

    public sealed record User(string Name, float Gb, string Text) {
        public string Upper { get; } = Name.ToUpperInvariant();         // (Cyber's, the terminal's)
        public string Short { get; } = Text.Replace(" GB", "G");        // (the terminal's)
    }
    User[] _top;
    public User[] Top => Volatile.Read(ref _top);      // the biggest first (5 at most); null: not read yet
    public double TopAt = double.NegativeInfinity;     // Clock seconds of the list
    Thread _worker;
    readonly AutoResetEvent _wake = new(false);
    volatile bool _stop;
    double _wantedUntil;

    // the list is wanted (again within 3 s, or the worker sleeps)
    public void WantTop(double now)
    {
        if (Fake) return;
        bool was = now < Volatile.Read(ref _wantedUntil);
        Volatile.Write(ref _wantedUntil, now + 3);
        if (_worker == null)
        {
            _worker = new Thread(Work) { IsBackground = true, Name = "OrbitOverlay memory", Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }
        else if (!was) _wake.Set();
    }

    void Work()
    {
        while (!_stop)
        {
            bool wanted = Clock.Now < Volatile.Read(ref _wantedUntil);
            if (wanted)
            {
                try { SetTop(Collect(), Clock.Now); }
                catch (Exception e) { Log.Warn("memory: the process list: " + e.Message); }
            }
            _wake.WaitOne(wanted ? (int)(TopEvery * 1000) : Timeout.Infinite);
        }
    }

    public void SetTop(User[] top, double at)
    {
        Volatile.Write(ref _top, top);
        TopAt = at;
        Version++;
    }

    // every process's private memory (what it took of the commit limit), summed by name, the 5 biggest
    static User[] Collect()
    {
        var sums = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                string n = p.ProcessName;
                if (p.Id != 0 && !string.IsNullOrEmpty(n)) sums[n] = sums.GetValueOrDefault(n) + p.PrivateMemorySize64;
            }
            catch { }
            finally { p.Dispose(); }
        }
        var list = new List<KeyValuePair<string, long>>(sums);
        list.Sort((a, b) => b.Value.CompareTo(a.Value));
        var top = new User[Math.Min(5, list.Count)];
        for (int i = 0; i < top.Length; i++) top[i] = Make(list[i].Key, list[i].Value / GB);
        return top;
    }

    public static User Make(string name, float gb) => new(name, gb, gb >= 100 ? $"{gb:0} GB" : $"{gb:0.0} GB");

    // "Unity 40.6 GB · VRChat 11.5 GB": the n biggest (the card's line)
    public static string Biggest(User[] top, int n)
    {
        if (top == null || top.Length == 0) return null;
        var parts = new List<string>();
        for (int i = 0; i < Math.Min(n, top.Length); i++) parts.Add($"{top[i].Name} {top[i].Text}");
        return string.Join(" · ", parts);
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _worker?.Join(500);
    }
}
