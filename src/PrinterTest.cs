using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Orbit;

// --snapshot's part for the printer widget (Sys/BambuLink.cs, WristPrinter.cs, OrbitApp.Printer.cs): the printer's reports parsed and
// merged from made-up JSON, a made-up announcement; the link against a made-up printer of the test's own on 127.0.0.1 (its MQTT broker
// and its camera, TLS with a certificate made for the run - never a real printer, nothing sent on the LAN): the code it is given, a
// print followed to its end and its card, a wrong code refused, another certificate not given the code, a printer not answering; the
// camera's hello and a frame decoded; the cards' words; the widget and opened in every style on made-up reports.
static class PrinterViewTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    const string Serial = "01P00TEST000042";

    // made-up reports: printing (45 %, 1 h 12 min left, layer 45 of 120, Benchy), with the camera's picture
    public static PrinterReport Fake() => PrinterReport.Fake(PrinterState.Printing);
    public static PrinterReport Picture() => WithPicture(Fake());
    public static PrinterReport Of(PrinterState s) => PrinterReport.Fake(s);

    static PrinterReport WithPicture(PrinterReport r)
    {
        (r.Camera, r.Frame, r.FrameW, r.FrameH, r.FrameSeq) = (PrinterCamera.Live, Frame(), FrameW, FrameH, 7);
        return r;
    }

    static PrinterReport Refused(bool pin)
    {
        var r = Of(PrinterState.Refused);
        r.PinChanged = pin;
        return r;
    }

    static PrinterReport Paused()
    {
        var r = Of(PrinterState.Paused);
        r.Stage = 6;
        return r;
    }

    // a made-up picture of a print on the bed (premultiplied BGRA, made once): a dark room, the bed, an orange print, the nozzle over it
    const int FrameW = 640, FrameH = 360;
    static uint[] _frame;
    static uint[] Frame()
    {
        if (_frame != null) return _frame;
        var px = new uint[FrameW * FrameH];
        for (int y = 0; y < FrameH; y++)
            for (int x = 0; x < FrameW; x++)
            {
                uint g = (uint)(26 + 30 * y / FrameH);
                uint c = 0xFF000000 | g << 16 | (g + 2) << 8 | (g + 8);
                if (y > 250 && y < 330 && x > 80 + (330 - y) / 2 && x < 560 - (330 - y) / 2) c = 0xFF454B58;      // the bed
                if (y > 170 && y <= 250 && x > 270 && x < 370) c = 0xFFF2A33A;                                    // the print (orange)
                if (y > 120 && y < 170 && x > 300 && x < 340) c = 0xFFB8BCC6;                                     // the nozzle
                px[y * FrameW + x] = c;
            }
        return _frame = px;
    }

    // ================= the data =================

    public static void DataChecks(string dir)
    {
        bool en = Lang.English;
        // ---- a full report, then changes merged into it ----
        const string full = """
            {"print":{"command":"push_status","msg":0,"gcode_state":"RUNNING","mc_percent":45,"mc_remaining_time":72,"layer_num":45,"total_layer_num":120,
             "nozzle_temper":218.6,"nozzle_target_temper":220,"bed_temper":59.8,"bed_target_temper":60,"subtask_name":"Benchy","wifi_signal":"-48dBm","stg_cur":0,
             "hms":[{"attr":50331904,"code":196615},{"attr":50331905,"code":262145}],
             "ams":{"ams":[{"id":"0","tray":[{"id":"0","tray_color":"F2A33AFF","tray_type":"PLA"},{"id":"1","tray_color":"161616FF","tray_type":"PETG"}]}],"tray_now":"1"},
             "vt_tray":{"id":"254","tray_type":"TPU","tray_color":"FFFFFFFF"},"lights_report":[{"node":"chamber_light","mode":"on"}],"upgrade_state":{"status":"IDLE"}}}
            """;
        var a = BambuLink.ParseForTest(full);
        Want($"printer parse: a full report - {a.state} {a.percent}% {a.remaining} min, layer {a.layer}/{a.layers}, nozzle {a.nozzle}, bed {a.bed}, '{a.job}', " +
             $"HMS {a.hms} (want 1: the Info one not), the filament {a.filament:X8} {a.type} (the AMS's slot 1), Wi-Fi {a.signal} -",
             a.state == PrinterState.Printing && a.percent == 45 && a.remaining == 72 && a.layer == 45 && a.layers == 120 && Math.Abs(a.nozzle - 218.6) < 1e-9 &&
             Math.Abs(a.bed - 59.8) < 1e-9 && a.job == "Benchy" && a.hms == 1 && a.filament == 0xFF161616 && a.type == "PETG" && a.signal == -48);
        var b = BambuLink.ParseForTest(full, """{"print":{"mc_percent":"46","command":"push_status"}}""", """{"print":{"layer_num":47}}""");
        Want($"printer parse: changes merged - {b.percent}% (a string's number), layer {b.layer}, the rest kept ({b.remaining} min, '{b.job}', {b.state}) -",
             b.percent == 46 && b.layer == 47 && b.remaining == 72 && b.job == "Benchy" && b.state == PrinterState.Printing);
        var c = BambuLink.ParseForTest(full, """{"print":{"gcode_state":"FINISH","mc_percent":100,"mc_remaining_time":0}}""");
        var d = BambuLink.ParseForTest(full, """{"print":{"gcode_state":"FAILED","print_error":50348044}}""");
        var e = BambuLink.ParseForTest(full, """{"print":{"gcode_state":"FAILED","print_error":50364419}}""");
        var f = BambuLink.ParseForTest(full, """{"print":{"gcode_state":"PAUSE","stg_cur":6}}""");
        Want($"printer parse: FINISH {c.state}, FAILED cancelled {d.state}, FAILED with an error {e.state}, PAUSE {f.state} -",
             c.state == PrinterState.Finished && d.state == PrinterState.Cancelled && e.state == PrinterState.Failed && f.state == PrinterState.Paused);
        var g = BambuLink.ParseForTest(full, """{"print":{"ams":{"tray_now":"254"}}}""");
        var h = BambuLink.ParseForTest("""{"print":{"gcode_state":"IDLE","gcode_file":"/data/Metadata/plate_1.gcode","subtask_name":"Prints/Cable clip.gcode.3mf"}}""");
        var h2 = BambuLink.ParseForTest("""{"print":{"gcode_state":"IDLE","gcode_file":"/sdcard/Hook v2.3mf"}}""");
        Want($"printer parse: the spool outside (254) {g.type} {g.filament:X8}; a name without its folder and extension '{h.job}', a file's when no name '{h2.job}' -",
             g.type == "TPU" && g.filament == 0xFFFFFFFF && h.job == "Cable clip" && h2.job == "Hook v2");
        var i = BambuLink.ParseForTest(full, "{\"print\":{\"mc_percent\":", "not json", "[]", "{\"info\":{\"command\":\"get_version\"}}");
        var none = BambuLink.ParseForTest("{\"system\":{\"led_mode\":\"on\"}}");
        Want($"printer parse: broken and other messages change nothing ({i.percent}%, {i.state}); no print report yet {none.state} -",
             i.percent == 45 && i.state == PrinterState.Printing && none.state == PrinterState.Unknown);
        Want($"printer: the states - IDLE {BambuLink.StateOf("IDLE", 0)}, PREPARE {BambuLink.StateOf("PREPARE", 0)}, SLICING {BambuLink.StateOf("SLICING", 0)}, an unknown one " +
             $"{BambuLink.StateOf("WHATEVER", 0)}; the error's text '{BambuLink.ErrorText(BambuLink.CancelledError)}' (want 0300-400C) -",
             BambuLink.StateOf("IDLE", 0) == PrinterState.Idle && BambuLink.StateOf("PREPARE", 0) == PrinterState.Preparing && BambuLink.StateOf("SLICING", 0) == PrinterState.Preparing &&
             BambuLink.StateOf("WHATEVER", 0) == PrinterState.Idle && BambuLink.ErrorText(BambuLink.CancelledError) == "0300-400C");
        // ---- a printer's announcement (SSDP NOTIFY), and ones that are not ----
        var link0 = new BambuLink { SsdpOff = true };
        string notify = "NOTIFY * HTTP/1.1\r\nHOST: 239.255.255.250:1990\r\nServer: UPnP/1.0\r\nLocation: 192.168.1.105\r\nNT: urn:bambulab-com:device:3dprinter:1\r\n" +
                        $"USN: {Serial}\r\nCache-Control: max-age=1800\r\nDevModel.bambu.com: N1\r\nDevName.bambu.com: Test printer\r\nDevConnect.bambu.com: cloud\r\n" +
                        "DevBind.bambu.com: occupied\r\nDevVersion.bambu.com: 01.09.00.00\r\n\r\n";
        link0.Announce(Encoding.ASCII.GetBytes(notify), IPAddress.Parse("192.168.1.105"), 1);
        link0.Announce(Encoding.ASCII.GetBytes(notify.Replace("192.168.1.105", "8.8.8.8").Replace(Serial, "PUBLIC0000001")), IPAddress.Parse("8.8.8.8"), 1);
        link0.Announce(Encoding.ASCII.GetBytes("NOTIFY * HTTP/1.1\r\nLocation: 192.168.1.20\r\nUSN: uuid:a-tv\r\nServer: Linux UPnP/1.0\r\n\r\n"), IPAddress.Parse("192.168.1.20"), 1);
        var found = link0.FoundForTest();
        Want($"printer: an announcement - {found.Length} printer (want 1: one on the internet, a TV not), {(found.Length > 0 ? $"{found[0].ip}, {found[0].model}, {found[0].fw}" : "-")} " +
             $"(want 192.168.1.105, N1, 01.09.00.00); its model '{BambuLink.ModelName("N1")}' -",
             found.Length == 1 && found[0].serial == Serial && found[0].ip == "192.168.1.105" && found[0].model == "N1" && found[0].fw == "01.09.00.00" &&
             BambuLink.ModelName("N1") == "A1 mini");
        link0.Dispose();
        // ---- the access code: protected for this Windows user, what can be one ----
        var kept = BambuLink.Protect("12345678"u8);
        var back = BambuLink.Unprotect(kept);
        bool round = back != null && Encoding.ASCII.GetString(back) == "12345678" && !kept.Contains("12345678");
        Want($"printer: the access code protected and back {round}; a broken one is none {BambuLink.Unprotect("bm90IGEga2V5") == null}; codes - '12345678' " +
             $"{BambuLink.CodeOk("12345678")}, 'ab cd' {BambuLink.CodeOk("ab cd")} (want False), '' {BambuLink.CodeOk("")} (want False) -",
             round && BambuLink.Unprotect("bm90IGEga2V5") == null && BambuLink.CodeOk("12345678") && !BambuLink.CodeOk("ab cd") && !BambuLink.CodeOk(""));
        if (back != null) Array.Clear(back);
        LinkChecks();
        // ---- the cards' words ----
        string Card(PrinterState s, int stage = 0, int err = 0, string job = "Benchy", int took = 84)
        {
            var n = PrinterCards.Card(new BambuLink.Note(s, job, TimeSpan.FromMinutes(took), false, err, null, stage));
            return n == null ? "null" : n.Title + " | " + n.Content;
        }
        var cards = new[] { Card(PrinterState.Finished), Card(PrinterState.Failed, err: 0x0300_8003), Card(PrinterState.Cancelled), Card(PrinterState.Paused, stage: 6),
            Card(PrinterState.Paused, stage: 16), Card(PrinterState.Finished, job: null, took: 0) };
        foreach (var x in cards) Log.Info("printer card: " + x);
        bool words = !en || cards[0] == "Print finished | Benchy · 1 h 24 min" && cards[1] == "Print failed | Benchy · Error 0300-8003" &&
                     cards[2] == "Print cancelled | Benchy" && cards[3] == "Print paused | The filament ran out · Benchy" &&
                     cards[4] == "Print paused | Benchy - see the printer." && cards[5] == "Print finished | Take it off the plate.";
        Want($"printer cards: every end its words{(en ? $", as meant {words}" : "")}; none for printing {Card(PrinterState.Printing) == "null"} -",
             words && Card(PrinterState.Printing) == "null" && Array.IndexOf(cards, "null") < 0);
        // ---- the setting: not written until set ----
        var opts = new JsonSerializerOptions { WriteIndented = true };
        string cfgJson = JsonSerializer.Serialize(new Config(), opts);
        var offCfg = JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(new Config { Printer = new PrinterConfig { Alerts = false, Ip = "192.168.1.105" } }, opts), opts);
        Want($"printer setting: a new config writes none {!cfgJson.Contains("\"Printer\"")}, its cards on {BambuLink.AlertsOn(new Config())}; switched off reads back off " +
             $"{!BambuLink.AlertsOn(offCfg)}, its address {offCfg.Printer?.Ip} -",
             !cfgJson.Contains("\"Printer\"") && BambuLink.AlertsOn(new Config()) && !BambuLink.AlertsOn(offCfg) && offCfg.Printer?.Ip == "192.168.1.105");
    }

    // ---- the link against a made-up printer on 127.0.0.1 ----

    static PrinterReport WaitFor(BambuLink link, Func<PrinterReport, bool> ok, double secs)
    {
        var until = DateTime.UtcNow.AddSeconds(secs);
        while (DateTime.UtcNow < until)
        {
            var r = link.Report;
            if (r != null && ok(r)) return r;
            Thread.Sleep(40);
        }
        return link.Report;
    }

    static void LinkChecks()
    {
        X509Certificate2 cert = null, other = null, issued = null;
        FakePrinter fp = null, fp2 = null, fp3 = null;
        var links = new List<BambuLink>();
        BambuLink Link(FakePrinter p, string code, string pin = null, string serial = Serial)
        {
            var l = new BambuLink { PortMqtt = p.MqttPort, PortCamera = p.CamPort, LoopbackOk = true, SsdpOff = true };
            l.Use("127.0.0.1", serial, "N1", BambuLink.Protect(Encoding.ASCII.GetBytes(code)), pin);
            l.Active = true;
            links.Add(l);
            return l;
        }
        try
        {
            cert = FakePrinter.Cert("Orbit test printer");
            other = FakePrinter.Cert("Another test printer");
            fp = new FakePrinter(cert, "12345678", Serial);
            fp.OnPushAll.Add("""{"print":{"command":"push_status","gcode_state":"RUNNING","mc_percent":45,"mc_remaining_time":72,"layer_num":45,"total_layer_num":120,"subtask_name":"Benchy","nozzle_temper":219.4,"nozzle_target_temper":220,"bed_temper":60.2,"bed_target_temper":60}}""");
            // the right code: connected, the print followed
            var link = Link(fp, "12345678");
            var r = WaitFor(link, x => x.State == PrinterState.Printing, 10);
            bool printing = r?.State == PrinterState.Printing && r.Percent == 45 && r.Job == "Benchy" && r.Layer == 45 && r.Pin != null;
            Want($"printer link: the made-up printer - the code it got {fp.LastCode == "12345678"} as user '{fp.LastUser}', its reports subscribed '{fp.Topic}', a full " +
                 $"report asked {fp.PushAlls}x; printing {r?.State} {r?.Percent}% '{r?.Job}', its certificate {(r?.Pin != null ? "seen" : "-")} -",
                 printing && fp.LastCode == "12345678" && fp.LastUser == "bblp" && fp.Topic == $"device/{Serial}/report" && fp.PushAlls >= 1);
            // a change: the percent; then the end - its card
            fp.Send("""{"print":{"mc_percent":46,"mc_remaining_time":70}}""");
            var r2 = WaitFor(link, x => x.Percent == 46, 6);
            fp.Send("""{"print":{"gcode_state":"FINISH","mc_percent":100,"mc_remaining_time":0}}""");
            var r3 = WaitFor(link, x => x.State == PrinterState.Finished, 6);
            BambuLink.Note note = default;
            bool card = false;
            var until = DateTime.UtcNow.AddSeconds(3);
            while (!card && DateTime.UtcNow < until) { card = link.Notes.TryDequeue(out note); if (!card) Thread.Sleep(40); }
            Want($"printer link: a change merged {r2?.Percent}% (want 46, the job kept '{r2?.Job}'); finished {r3?.State}, its card {card} ({note.State}, '{note.Job}') -",
                 r2?.Percent == 46 && r2.Job == "Benchy" && r3?.State == PrinterState.Finished && card && note.State == PrinterState.Finished && note.Job == "Benchy");
            // the camera, while its picture is wanted: the hello with the code, a frame decoded
            link.WantCamera = true;
            var rc = WaitFor(link, x => x.Frame != null, 10);
            uint mid = rc?.Frame != null ? rc.Frame[rc.FrameH / 2 * rc.FrameW + rc.FrameW / 2] : 0;
            int rr = (int)(mid >> 16 & 0xFF), gg = (int)(mid >> 8 & 0xFF), bb = (int)(mid & 0xFF);
            bool colour = Math.Abs(rr - 200) < 16 && Math.Abs(gg - 60) < 16 && Math.Abs(bb - 40) < 16;
            Want($"printer camera: its hello {fp.HelloOk} (the code, user bblp), a frame {rc?.FrameW}x{rc?.FrameH} (want 320x180), its colour {rr},{gg},{bb} (want ~200,60,40), " +
                 $"live {rc?.Camera} -", fp.HelloOk && rc?.FrameW == 320 && rc.FrameH == 180 && colour && rc.Camera == PrinterCamera.Live);
            link.WantCamera = false;
            var roff = WaitFor(link, x => x.Camera == PrinterCamera.Off && x.Frame == null, 8);
            Want($"printer camera: let go out of view - {roff?.Camera}, no picture {roff?.Frame == null} -", roff?.Camera == PrinterCamera.Off && roff.Frame == null);
            // the certificate remembered, another one at the address: the code not given
            string pin = r?.Pin;
            fp2 = new FakePrinter(other, "12345678", Serial);
            int got0 = fp2.Connects;
            var link3 = Link(fp2, "12345678", pin);
            var r5 = WaitFor(link3, x => x.State == PrinterState.Refused, 10);
            Want($"printer link: another certificate than the one remembered - {r5?.State}, said so {r5?.PinChanged}, the code not sent ({fp2.Connects - got0} CONNECTs, want 0) -",
                 r5?.State == PrinterState.Refused && r5.PinChanged && fp2.Connects == got0);
            // a wrong code: refused, said so
            var link2 = Link(fp, "87654321");
            var r4 = WaitFor(link2, x => x.State == PrinterState.Refused, 10);
            Want($"printer link: a wrong code - {r4?.State} (want Refused), not the certificate's fault {r4?.PinChanged == false} -", r4?.State == PrinterState.Refused && !r4.PinChanged);
            // nobody at the port: connecting, then offline
            var gone = new TcpListener(IPAddress.Loopback, 0);
            gone.Start();
            int dead = ((IPEndPoint)gone.LocalEndpoint).Port;
            gone.Stop();
            var link4 = new BambuLink { PortMqtt = dead, PortCamera = dead, LoopbackOk = true, SsdpOff = true };
            link4.Use("127.0.0.1", Serial, "N1", BambuLink.Protect("12345678"u8), null);
            link4.Active = true;
            links.Add(link4);
            var r6 = WaitFor(link4, x => x.State == PrinterState.Offline, 12);
            // no code: nothing tried
            var link5 = new BambuLink { PortMqtt = fp.MqttPort, LoopbackOk = true, SsdpOff = true };
            int c0 = fp.Connects;
            link5.Use("127.0.0.1", Serial, "N1", null, null);
            link5.Active = true;
            links.Add(link5);
            var r7 = WaitFor(link5, x => x.State == PrinterState.NoCode, 6);
            Thread.Sleep(300);
            Want($"printer link: nobody at the address - {r6?.State} (want Offline); no code - {r7?.State}, no connection tried {fp.Connects == c0} -",
                 r6?.State == PrinterState.Offline && r7?.State == PrinterState.NoCode && fp.Connects == c0);
            // no serial typed: the printer's certificate is issued to it (a Bambu printer's is) - its reports subscribed with that one
            issued = FakePrinter.Cert(Serial);
            fp3 = new FakePrinter(issued, "12345678", Serial);
            fp3.OnPushAll.AddRange(fp.OnPushAll);
            var link6 = Link(fp3, "12345678", serial: null);
            var r8 = WaitFor(link6, x => x.State == PrinterState.Printing, 10);
            Want($"printer link: no serial typed - learnt from the certificate {r8?.Serial == Serial}, its reports '{fp3.Topic}', printing {r8?.State} -",
                 r8?.Serial == Serial && fp3.Topic == $"device/{Serial}/report" && r8.State == PrinterState.Printing);
        }
        catch (Exception e) { Log.Error("printer link: " + e); Want("printer link: ran to the end", false); }
        finally
        {
            foreach (var l in links) { l.Active = false; l.Dispose(); }
            Thread.Sleep(200);
            fp?.Dispose();
            fp2?.Dispose();
            fp3?.Dispose();
            cert?.Dispose();
            other?.Dispose();
            issued?.Dispose();
        }
    }

    // A made-up printer: an MQTT broker (TLS, its own certificate) that takes CONNECT (user bblp, the access code), SUBSCRIBE and a
    // pushall, answers pings and sends what the test gives it; a camera (TLS) that checks the 80-byte hello and sends JPEG frames.
    sealed class FakePrinter : IDisposable
    {
        readonly X509Certificate2 _cert;
        readonly TcpListener _mqtt, _cam;
        readonly string _code, _serial;
        public readonly int MqttPort, CamPort;
        public readonly List<string> OnPushAll = new();
        public volatile int Connects, PushAlls;
        public volatile bool HelloOk;
        public volatile string LastCode, LastUser, Topic;
        readonly List<BlockingCollection<byte[]>> _outs = new();
        readonly byte[] _jpeg;
        volatile bool _stop;

        public FakePrinter(X509Certificate2 cert, string code, string serial)
        {
            (_cert, _code, _serial) = (cert, code, serial);
            using (var bmp = new Bitmap(320, 180))
            {
                using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(200, 60, 40));
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Jpeg);
                _jpeg = ms.ToArray();
            }
            _mqtt = new TcpListener(IPAddress.Loopback, 0);
            _mqtt.Start();
            MqttPort = ((IPEndPoint)_mqtt.LocalEndpoint).Port;
            _cam = new TcpListener(IPAddress.Loopback, 0);
            _cam.Start();
            CamPort = ((IPEndPoint)_cam.LocalEndpoint).Port;
            new Thread(() => Accept(_mqtt, Broker)) { IsBackground = true, Name = "test printer mqtt" }.Start();
            new Thread(() => Accept(_cam, Camera)) { IsBackground = true, Name = "test printer camera" }.Start();
        }

        // a certificate of the run's own (its key exported and imported again: Windows' TLS takes no ephemeral key)
        public static X509Certificate2 Cert(string name)
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=" + name, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var c = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            return new X509Certificate2(c.Export(X509ContentType.Pkcs12));
        }

        void Accept(TcpListener l, Action<TcpClient> serve)
        {
            while (!_stop)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch (Exception) { return; }
                new Thread(() => { try { serve(c); } catch (Exception) { } finally { c.Dispose(); } }) { IsBackground = true }.Start();
            }
        }

        // a report for every connection there
        public void Send(string json)
        {
            var p = Publish(json);
            lock (_outs) foreach (var o in _outs) o.Add(p);
        }

        byte[] Publish(string json)
        {
            var topic = Encoding.ASCII.GetBytes($"device/{_serial}/report");
            var payload = Encoding.UTF8.GetBytes(json);
            int body = 2 + topic.Length + payload.Length;
            var ms = new MemoryStream();
            ms.WriteByte(0x30);
            Len(ms, body);
            ms.WriteByte((byte)(topic.Length >> 8)); ms.WriteByte((byte)topic.Length);
            ms.Write(topic);
            ms.Write(payload);
            return ms.ToArray();
        }

        static void Len(Stream s, int len)
        {
            do { byte d = (byte)(len % 128); len /= 128; if (len > 0) d |= 0x80; s.WriteByte(d); } while (len > 0);
        }

        static byte[] Read(Stream s, out int type)
        {
            int b0 = s.ReadByte();
            if (b0 < 0) throw new EndOfStreamException();
            int len = 0, mul = 1;
            for (int i = 0; i < 4; i++)
            {
                int d = s.ReadByte();
                if (d < 0) throw new EndOfStreamException();
                len += (d & 127) * mul;
                mul *= 128;
                if ((d & 128) == 0) break;
            }
            var b = new byte[len];
            int got = 0;
            while (got < len) { int k = s.Read(b, got, len - got); if (k <= 0) throw new EndOfStreamException(); got += k; }
            type = b0 >> 4;
            return b;
        }

        static string Str(byte[] b, ref int at)
        {
            int n = b[at] << 8 | b[at + 1];
            string s = Encoding.UTF8.GetString(b, at + 2, n);
            at += 2 + n;
            return s;
        }

        void Broker(TcpClient c)
        {
            using var ssl = new SslStream(c.GetStream(), false);
            ssl.AuthenticateAsServer(_cert, false, false);
            var outq = new BlockingCollection<byte[]>();
            lock (_outs) _outs.Add(outq);
            var writer = new Thread(() =>
            {
                try { foreach (var p in outq.GetConsumingEnumerable()) { ssl.Write(p); ssl.Flush(); } }
                catch (Exception) { }
            }) { IsBackground = true };
            writer.Start();
            try
            {
                while (!_stop)
                {
                    var b = Read(ssl, out int type);
                    switch (type)
                    {
                        case 1:             // CONNECT: the protocol's name, its level, flags, keep-alive, the client's id, the user, the password
                        {
                            Connects++;
                            int at = 0;
                            Str(b, ref at);
                            at += 4;
                            Str(b, ref at);
                            LastUser = Str(b, ref at);
                            LastCode = Str(b, ref at);
                            outq.Add(new byte[] { 0x20, 2, 0, (byte)(LastCode == _code && LastUser == "bblp" ? 0 : 5) });
                            break;
                        }
                        case 8:             // SUBSCRIBE: its id, the topic
                        {
                            int at = 2;
                            Topic = Str(b, ref at);
                            outq.Add(new byte[] { 0x90, 3, b[0], b[1], Topic == $"device/{_serial}/report" ? (byte)0 : (byte)0x80 });
                            break;
                        }
                        case 3:             // PUBLISH: a pushall asks for the full report
                        {
                            int at = 0;
                            string topic = Str(b, ref at);
                            string msg = Encoding.UTF8.GetString(b, at, b.Length - at);
                            if (topic == $"device/{_serial}/request" && msg.Contains("\"pushall\""))
                            {
                                PushAlls++;
                                foreach (var j in OnPushAll) outq.Add(Publish(j));
                            }
                            break;
                        }
                        case 12: outq.Add(new byte[] { 0xD0, 0 }); break;      // PINGREQ
                        case 14: return;                                         // DISCONNECT
                    }
                }
            }
            finally
            {
                lock (_outs) _outs.Remove(outq);
                outq.CompleteAdding();
            }
        }

        void Camera(TcpClient c)
        {
            using var ssl = new SslStream(c.GetStream(), false);
            ssl.AuthenticateAsServer(_cert, false, false);
            var hello = new byte[80];
            int got = 0;
            while (got < 80) { int k = ssl.Read(hello, got, 80 - got); if (k <= 0) return; got += k; }
            bool ok = BitConverter.ToUInt32(hello, 0) == 0x40 && BitConverter.ToUInt32(hello, 4) == 0x3000 &&
                      Encoding.ASCII.GetString(hello, 16, 4) == "bblp" && hello[20] == 0 && Encoding.ASCII.GetString(hello, 48, _code.Length) == _code;
            HelloOk = ok;
            if (!ok) return;
            var head = new byte[16];
            BitConverter.GetBytes(_jpeg.Length).CopyTo(head, 0);
            BitConverter.GetBytes(1).CopyTo(head, 8);
            while (!_stop)
            {
                ssl.Write(head);
                ssl.Write(_jpeg);
                ssl.Flush();
                Thread.Sleep(300);
            }
        }

        public void Dispose()
        {
            _stop = true;
            try { _mqtt.Stop(); } catch (Exception) { }
            try { _cam.Stop(); } catch (Exception) { }
            lock (_outs) foreach (var o in _outs) o.CompleteAdding();
        }
    }

    // ================= the widget =================

    // per style: the face printing with the picture, the face finished, opened printing, opened with the picture zoomed (or paused),
    // opened not set up
    public static readonly List<(string tag, string[] shots)> Preview = new();

    static List<WatchWidget> Face() => new()
    {
        new() { Type = "printer", X = 0, Y = 0, W = 2, H = 2 }, new() { Type = "printer", X = 2, Y = 0, W = 2, H = 1 }, new() { Type = "printer", X = 4, Y = 0, W = 1, H = 1 },
        new() { Type = "fbtcal", X = 5, Y = 0 }, new() { Type = "time", X = 2, Y = 1, W = 2, H = 1 }, new() { Type = "battery", X = 4, Y = 1, W = 2, H = 1 },
        new() { Type = "net", X = 0, Y = 2, W = 2, H = 1 }, new() { Type = "room", X = 2, Y = 2, W = 2, H = 1 }, new() { Type = "volume", X = 4, Y = 2 }, new() { Type = "mic", X = 5, Y = 2 },
        new() { Type = "keyboard", X = 0, Y = 3 }, new() { Type = "desktops", X = 1, Y = 3 }, new() { Type = "recenter", X = 2, Y = 3 },
        new() { Type = "layout", X = 3, Y = 3 }, new() { Type = "night", X = 4, Y = 3 }, new() { Type = "settings", X = 5, Y = 3 },
    };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background);
        var (p0, pc0, f0, n0) = (data.Printer, cfg.Data.Printer, data.Fbt, data.Net);
        try
        {
            wcfg.Face = "custom";
            wcfg.Background = "panel";
            wcfg.Grid = null;
            wcfg.Pages = null;
            wcfg.Page = 0;
            wcfg.Widgets = Face();
            cfg.Data.Printer = null;
            data.Fbt ??= FbtViewTools.Fake();
            data.Net ??= NetViewTools.Fake();
            data.Printer = Picture();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string face = Path.Combine(dir, $"wrist_printer{tag}.png");
            wrist.Surf.SavePng(gpu, face);
            string shown = wrist.PrinterShown(data);
            wrist.OpenForTest("printer");
            wrist.Draw(data); wrist.Draw(data);
            string open = Path.Combine(dir, $"wrist_open_printer{tag}.png");
            wrist.Surf.SavePng(gpu, open);
            string status = wrist.PrinterStatusShown(data);
            void Tap(string id)
            {
                var p = wrist.ControlPoint(data, id);
                if (p is not { } pp) return;
                wrist.PointerMove(Hand.Left, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, true, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, false, pp); wrist.Draw(data);
                wrist.PointerLeave(Hand.Left); wrist.Draw(data);
            }
            // the cards' switch: off, then on again (the snapshot's own config)
            bool OnNow() => BambuLink.AlertsOn(cfg.Data);
            bool on0 = OnNow();
            Tap(Theme.Classic ? "wdpr95al" : "wdpral");
            bool off = !OnNow();
            Tap(Theme.Classic ? "wdpr95al" : "wdpral");
            bool on1 = OnNow();
            // the picture zoomed (Modern / Cyber: a tap on it), back with a tap
            string second = open;
            bool zoomOk = true;
            if (!Theme.Classic)
            {
                Tap("wdprpic");
                wrist.Draw(data); wrist.Draw(data);
                second = Path.Combine(dir, $"wrist_open_printer_zoom{tag}.png");
                wrist.Surf.SavePng(gpu, second);
                bool zoomed = wrist.ControlPoint(data, "wdprz") != null;
                Tap("wdprz");
                wrist.Draw(data);
                zoomOk = zoomed && wrist.ControlPoint(data, "wdprpic") != null;
            }
            wrist.CloseForTest();
            // paused (the filament ran out): opened in the retro styles' second picture
            data.Printer = Paused();
            wrist.Settle();
            if (Theme.Classic)
            {
                wrist.OpenForTest("printer");
                wrist.Draw(data); wrist.Draw(data);
                second = Path.Combine(dir, $"wrist_open_printer_paused{tag}.png");
                wrist.Surf.SavePng(gpu, second);
                wrist.CloseForTest();
            }
            string pausedShown = wrist.PrinterShown(data);
            // finished: the face
            data.Printer = Of(PrinterState.Finished);
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string done = Path.Combine(dir, $"wrist_printer_done{tag}.png");
            wrist.Surf.SavePng(gpu, done);
            string doneShown = wrist.PrinterShown(data);
            // not set up: opened
            data.Printer = Of(PrinterState.NoCode);
            wrist.Settle();
            wrist.OpenForTest("printer");
            wrist.Draw(data); wrist.Draw(data);
            string setup = Path.Combine(dir, $"wrist_open_printer_setup{tag}.png");
            wrist.Surf.SavePng(gpu, setup);
            wrist.CloseForTest();
            data.Printer = null;
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string none = wrist.PrinterShown(data);
            // what a frame allocates at rest with only these widgets on the face (want 0) - the picture there
            data.Printer = Picture();
            wcfg.Widgets = Face().FindAll(x => x.Type == "printer");
            wrist.Settle();
            var miss = Lang.Miss;
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long perFrame = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.OnThisDayAllocTypes("printer" + tag, () => wrist.Draw(data));
            Lang.Miss = miss;
            string want = 45.ToString(System.Globalization.CultureInfo.CurrentCulture) + "%";
            Want($"printer view{tag}: the percent '{shown}' (want '{want}'), opened '{status}' (want '{Lang.F("Layer {0} / {1}", 45, 120)}'), paused '{pausedShown}', " +
                 $"finished '{doneShown}' (want '{Lang.C("printer", "Done")}'), nothing yet '{none}' (want '–'); its card's switch on {on0}, a tap off {off}, again on {on1}" +
                 $"{(Theme.Classic ? "" : $"; the picture zoomed and back {zoomOk}")} -",
                 shown == want && status == Lang.F("Layer {0} / {1}", 45, 120) && pausedShown == Lang.T("Paused") && doneShown == Lang.C("printer", "Done") && none == "–" &&
                 on0 && off && on1 && zoomOk);
            Want($"printer view{tag}: a frame at rest with only these widgets on the face {perFrame} B (want 0)", perFrame == 0);
            Preview.RemoveAll(p => p.tag == tag);
            Preview.Add((tag, new[] { face, done, open, second, setup }));
        }
        catch (Exception e) { Log.Error("printer view: " + e); Want($"printer view{tag}: ran to the end", false); }
        finally
        {
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (data.Printer, cfg.Data.Printer, data.Fbt, data.Net) = (p0, pc0, f0, n0);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background) = keep;
        }
    }

    // the layout check's other states of the opened view
    static void States()
    {
        Tools.LayoutOpenStates["printer"] = (new List<(string, Action<WristPanel, PanelData>)>
        {
            ("picture", (w, d) => d.Printer = Picture()), ("zoom", (w, d) => { d.Printer = Picture(); w.PrinterZoomForTest(true); }),
            ("preparing", (w, d) => d.Printer = Of(PrinterState.Preparing)), ("paused", (w, d) => d.Printer = Paused()),
            ("finished", (w, d) => d.Printer = Of(PrinterState.Finished)), ("failed", (w, d) => d.Printer = Of(PrinterState.Failed)),
            ("cancelled", (w, d) => d.Printer = Of(PrinterState.Cancelled)), ("idle", (w, d) => d.Printer = WithPicture(Of(PrinterState.Idle))),
            ("nocode", (w, d) => d.Printer = Of(PrinterState.NoCode)), ("refused", (w, d) => d.Printer = Refused(false)), ("pin", (w, d) => d.Printer = Refused(true)),
            ("offline", (w, d) => d.Printer = Of(PrinterState.Offline)), ("noprinter", (w, d) => d.Printer = Of(PrinterState.NoPrinter)),
            ("connecting", (w, d) => d.Printer = Of(PrinterState.Connecting)), ("none", (w, d) => d.Printer = null),
        }, (w, d) => { w.PrinterZoomForTest(false); d.Printer = Fake(); });
    }

    // ORBIT_SNAP_ONLY=printer: the data checks (the made-up printer too), the widget in every style with the layout check, the preview
    // sheet - in seconds
    public static int Only(WristPanel wrist, PanelData data, ConfigStore cfg, Painter painter, Gpu gpu, string dir)
    {
        int failed0 = Tools.WantsFailed, layout = 0;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = Tools.SnapCulture;
        DataChecks(dir);
        States();
        foreach (var (style, tag) in new[] { ("modern", ""), ("classic", "_95"), ("xp", "_xp"), ("aero", "_aero"), ("mac", "_mac"), ("terminal", "_term"), (CyberHud.Id, "_cyber") })
        {
            cfg.Data.Appearance = new AppearanceConfig { Style = style, Clock24h = true };
            Theme.Apply(cfg.Data.Appearance);
            Run(wrist, data, cfg, gpu, dir, tag);
            data.Printer = Fake();
            string f0 = cfg.Data.Wrist.Face;
            layout += Tools.LayoutCheckFor(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", "printer");
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        Tools.LayoutOpenStates.Remove("printer");
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout printer: {layout} problem(s) in every style");
        Log.Info("snapshot (printer only) written to " + dir);
        return layout > 0 ? 1 : Tools.WantsExit(failed0);
    }

    public static void PreviewSheet(string dir)
    {
        if (Preview.Count == 0) return;
        const int W = 640, H = 440, Gap = 12, Label = 26;
        using var sheet = new Bitmap(5 * W + 6 * Gap, Preview.Count * (H + Label + Gap) + Gap);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(255, 32, 34, 40));
            using var font = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
            for (int i = 0; i < Preview.Count; i++)
            {
                var (t, shots) = Preview[i];
                float y = Gap + i * (H + Label + Gap);
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: printing with the camera's picture, finished, opened, {(t is "" or "_cyber" ? "the picture zoomed" : "paused")}, " +
                             "not set up (made-up reports)", font, Brushes.White, Gap, y + 4);
                int k = 0;
                foreach (var f in shots)
                {
                    using (var b = new Bitmap(f)) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
                    k++;
                }
            }
        }
        string path = Path.Combine(dir, "printer_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("printer: every style side by side: " + path);
    }
}
