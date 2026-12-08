// OrbitOverlay's Unity bridge: tells OrbitOverlay on this PC what the VRChat SDK is doing - a build started, done or failed; an upload's
// progress, done or failed - so the watch shows it and a card comes in VR (OrbitOverlay: Sys/UnityLink.cs).
// It listens to the SDK's own public builder events (IVRCSdkBuilderApi, VRChat SDK 3.4+) and sends one small JSON per step over UDP to
// 127.0.0.1:42070 - this PC only, nothing leaves it, nothing is read back. It changes nothing in the project and adds no menu.
// Remove it by deleting this folder (Assets/OrbitBridge).
#if UNITY_EDITOR && ORBIT_VRCSDK
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEditor;
using VRC.SDKBase.Editor;

namespace OrbitOverlay.Bridge
{
    [InitializeOnLoad]
    static class OrbitUnityBridge
    {
        const int Port = 42070;
        static readonly IPEndPoint To = new IPEndPoint(IPAddress.Loopback, Port);
        static readonly object Gate = new object();
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static UdpClient _udp;
        static object _hooked;
        static string _project, _scene;
        static double _lastProgress = -1;
        static float _lastPct = -1;

        static OrbitUnityBridge()
        {
            // (main thread: what the messages say about the project, read here once)
            try { _project = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(UnityEngine.Application.dataPath)); }
            catch (Exception) { _project = null; }
            VRCSdkControlPanel.OnSdkPanelEnable += (sender, e) => EditorApplication.delayCall += Hook;
            EditorApplication.delayCall += Hook;
            AssemblyReloadEvents.beforeAssemblyReload += () => { lock (Gate) { _udp?.Close(); _udp = null; } };
        }

        // the SDK panel's builder (made again when the panel opens): its events, once
        static void Hook()
        {
            try
            {
                if (!EditorWindow.HasOpenInstances<VRCSdkControlPanel>()) return;
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkBuilderApi>(out var b) || b == null || ReferenceEquals(b, _hooked)) return;
                _hooked = b;
                b.OnSdkBuildStart += (s, e) => { _scene = Scene(); Send("build", "start"); };
                b.OnSdkBuildProgress += (s, status) => Send("build", "progress", status: status);
                b.OnSdkBuildSuccess += (s, e) => Send("build", "ok");
                b.OnSdkBuildError += (s, error) => Send("build", "error", error: error);
                b.OnSdkUploadStart += (s, e) => { _lastPct = -1; _lastProgress = -1; Send("upload", "start"); };
                b.OnSdkUploadProgress += (s, p) => Progress(p.status, p.percentage);
                b.OnSdkUploadSuccess += (s, e) => Send("upload", "ok");
                b.OnSdkUploadError += (s, error) => Send("upload", "error", error: error);
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("OrbitOverlay bridge: " + e.Message); }
        }

        static string Scene()
        {
            try { return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name; }
            catch (Exception) { return null; }
        }

        // the upload's progress: at most 4 a second, or a whole percent more, or another step
        static void Progress(string status, float pct)
        {
            double now = Clock.Elapsed.TotalSeconds;
            if (now - _lastProgress < 0.25 && Math.Abs(pct - _lastPct) < 0.01f) return;
            _lastProgress = now;
            _lastPct = pct;
            Send("upload", "progress", status: status, pct: pct);
        }

        static void Send(string what, string state, string error = null, string status = null, float pct = -1)
        {
            try
            {
                var sb = new StringBuilder(160);
                sb.Append("{\"v\":1,\"what\":\"").Append(what).Append("\",\"state\":\"").Append(state).Append('"');
                Str(sb, "project", _project);
                Str(sb, "scene", _scene);
                Str(sb, "error", error);
                Str(sb, "status", status);
                if (pct >= 0) sb.Append(",\"pct\":").Append(Math.Round(Math.Min(1, pct), 4).ToString(System.Globalization.CultureInfo.InvariantCulture));
                sb.Append('}');
                var bytes = Encoding.UTF8.GetBytes(sb.ToString());
                if (bytes.Length > 4000) return;
                lock (Gate)
                {
                    _udp ??= new UdpClient(AddressFamily.InterNetwork);
                    _udp.Send(bytes, bytes.Length, To);
                }
            }
            catch (Exception) { }          // OrbitOverlay not running: nobody listens, nothing to say
        }

        static void Str(StringBuilder sb, string name, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (value.Length > 400) value = value.Substring(0, 400);
            sb.Append(",\"").Append(name).Append("\":\"");
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
#endif
