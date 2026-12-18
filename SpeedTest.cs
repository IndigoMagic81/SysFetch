using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace SysFetch
{
    sealed class SpeedServer
    {
        public string Name, Short, Url;
        public bool Cloudflare;
    }

    static class SpeedServers
    {
        // Free, public, no-key download endpoints.
        public static readonly SpeedServer[] All =
        {
            new SpeedServer { Name = "Auto · Cloudflare (nearest edge)", Short = "Cloudflare", Cloudflare = true,
                              Url = "https://speed.cloudflare.com/__down?bytes=50000000" },
            new SpeedServer { Name = "Leaseweb · Washington DC", Short = "Leaseweb DC",
                              Url = "http://speedtest.wdc2.us.leaseweb.net/1000mb.bin" },
            new SpeedServer { Name = "Leaseweb · New York", Short = "Leaseweb NY",
                              Url = "http://speedtest.nyc1.us.leaseweb.net/1000mb.bin" },
            new SpeedServer { Name = "Hetzner · Ashburn VA", Short = "Hetzner VA",
                              Url = "https://ash-speed.hetzner.com/1GB.bin" },
            new SpeedServer { Name = "Linode · Newark NJ", Short = "Linode NJ",
                              Url = "http://speedtest.newark.linode.com/100MB-newark.bin" },
        };

        public static SpeedServer Find(string name) => All.FirstOrDefault(s => s.Name == name) ?? All[0];
    }

    enum SpeedState { Idle, Ping, Download, Done, Failed }

    sealed class SpeedTest
    {
        const int Streams = 6;
        const double Duration = 8.0, Warmup = 1.5;

        public volatile SpeedState State = SpeedState.Idle;
        public double LiveMbps, ResultMbps, PingMs = -1, Elapsed;
        public SpeedServer Server;
        public string Error = "";

        volatile bool cancel, stop;
        long total;
        int errors;
        readonly List<HttpWebRequest> active = new List<HttpWebRequest>();
        static readonly Random Rnd = new Random();

        public bool Busy => State == SpeedState.Ping || State == SpeedState.Download;

        public void Start(SpeedServer s)
        {
            if (Busy) return;
            Server = s; cancel = false; stop = false; Error = "";
            LiveMbps = 0; Elapsed = 0; PingMs = -1;
            State = SpeedState.Ping;
            new Thread(() => Run(s)) { IsBackground = true, Name = "SysFetch speedtest" }.Start();
        }

        public void Cancel() { cancel = true; stop = true; AbortAll(); }

        void Run(SpeedServer s)
        {
            try
            {
                ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 32);
                ServicePointManager.Expect100Continue = false;
                try { ServicePointManager.FindServicePoint(new Uri(s.Url)).ConnectionLimit = 32; } catch { }

                PingMs = Ping(s);
                if (cancel) { State = SpeedState.Idle; return; }

                State = SpeedState.Download;
                double r = Download(s);
                if (cancel) { State = SpeedState.Idle; return; }
                if (r <= 0) throw new Exception("no data received");
                ResultMbps = r;
                State = SpeedState.Done;
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                State = cancel ? SpeedState.Idle : SpeedState.Failed;
            }
        }

        static string Bust(SpeedServer s) => s.Cloudflare ? "&measId=" + Rnd.Next() + Rnd.Next() : "";

        double Ping(SpeedServer s)
        {
            string url = s.Cloudflare ? "https://speed.cloudflare.com/__down?bytes=0" : s.Url;
            var times = new List<double>();
            for (int i = 0; i < 5 && !cancel; i++)
            {
                var req = (HttpWebRequest)WebRequest.Create(url + Bust(s));
                req.Method = s.Cloudflare ? "GET" : "HEAD";
                req.Timeout = 6000;
                req.KeepAlive = true;
                req.ConnectionGroupName = "ping";
                var sw = Stopwatch.StartNew();
                try
                {
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        sw.Stop();
                        using (var st = resp.GetResponseStream()) st.CopyTo(Stream.Null);
                    }
                    if (i > 0) times.Add(sw.Elapsed.TotalMilliseconds); // first one includes TCP/TLS setup
                }
                catch (WebException) { if (i == 0) throw new Exception("server unreachable"); }
            }
            return times.Count > 0 ? times.Min() : -1;
        }

        double Download(SpeedServer s)
        {
            total = 0; errors = 0;
            var sw = Stopwatch.StartNew();
            var threads = new List<Thread>();
            for (int i = 0; i < Streams; i++)
            {
                var t = new Thread(() => StreamLoop(s)) { IsBackground = true };
                threads.Add(t);
                t.Start();
            }

            var samples = new List<(double t, long b)> { (0, 0) };
            while (!cancel)
            {
                Thread.Sleep(100);
                double now = sw.Elapsed.TotalSeconds;
                long b = Interlocked.Read(ref total);
                samples.Add((now, b));
                Elapsed = now;

                var then = samples.FirstOrDefault(x => x.t >= now - 1.0);
                if (now - then.t > 0.05) LiveMbps = (b - then.b) * 8.0 / 1e6 / (now - then.t);

                if (now >= Duration) break;
                if (now > 4 && b == 0) break;
                if (threads.All(t => !t.IsAlive)) break;
            }

            stop = true;
            AbortAll();
            foreach (var t in threads) t.Join(1500);

            var last = samples[samples.Count - 1];
            var start = samples.FirstOrDefault(x => x.t >= Warmup);
            if (start.t <= 0 || last.t - start.t < 1.0) start = samples[0];
            if (last.t - start.t <= 0) return 0;
            return (last.b - start.b) * 8.0 / 1e6 / (last.t - start.t);
        }

        void StreamLoop(SpeedServer s)
        {
            var buf = new byte[1 << 17];
            while (!stop)
            {
                HttpWebRequest req = null;
                try
                {
                    req = (HttpWebRequest)WebRequest.Create(s.Url + Bust(s));
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    req.KeepAlive = true;
                    req.AllowReadStreamBuffering = false;
                    req.AutomaticDecompression = DecompressionMethods.None;
                    lock (active) active.Add(req);
                    if (stop) break;
                    using (var resp = req.GetResponse())
                    using (var st = resp.GetResponseStream())
                    {
                        int n;
                        while (!stop && (n = st.Read(buf, 0, buf.Length)) > 0)
                            Interlocked.Add(ref total, n);
                    }
                }
                catch
                {
                    if (stop) break;
                    if (Interlocked.Increment(ref errors) > 40) break;
                    Thread.Sleep(250);
                }
                finally
                {
                    if (req != null) lock (active) active.Remove(req);
                }
            }
        }

        void AbortAll()
        {
            HttpWebRequest[] reqs;
            lock (active) reqs = active.ToArray();
            foreach (var r in reqs) { try { r.Abort(); } catch { } }
        }
    }
}
