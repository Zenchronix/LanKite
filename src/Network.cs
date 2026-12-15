using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace LanKite
{
    public sealed class Network : IDisposable
    {
        public const int Port = Peer.DefaultPort;
        public readonly Identity Me;
        readonly bool localTest;
        readonly int preferred;
        readonly object listenerGate = new object ();
        readonly List<TcpListener> listeners = new List<TcpListener>();
        volatile int listenPort;
        int recoveryTicks;
        readonly SemaphoreSlim slots = new SemaphoreSlim(6);
        volatile bool stopping;
        // Only one modal question at a time. Several senders can still transfer concurrently.
        readonly SemaphoreSlim prompting = new SemaphoreSlim(1, 1);
        public bool Online
        {
            get
            {
                return Me.Pref.Welcomed && Me.Pref.Mode != "hidden" && !stopping;
            }
        }

        UdpClient udp;
        System.Threading.Timer timer;
        public int ListenPort
        {
            get
            {
                return listenPort;
            }
        }

        internal int DiscoveryPort { get; private set; }

        public Func<Peer, string, bool> Match = (p, code) => false;
        public Func<bool> Visible = () => false;
        public Func<Transfer, bool> Accept = t => false;
        public Action<Peer> Found = p =>
        {
        };
        public Action<Transfer> Begin = t =>
        {
        };
        public Action<Transfer, Exception> End = (t, error) =>
        {
        };
        public Action<string> Notice = s =>
        {
        };
        public Network(Identity me, bool loopbackTest = false) : this(me, loopbackTest, loopbackTest ? 0 : Port)
        {
        }

        internal Network(Identity me, bool loopbackTest, int preferredPort)
        {
            Me = me;
            localTest = loopbackTest;
            preferred = preferredPort;
            listenPort = preferred;
        }

        static bool Conflict(SocketException e)
        {
            return e.SocketErrorCode == SocketError.AddressAlreadyInUse || e.SocketErrorCode == SocketError.AccessDenied;
        }

        bool BindTcp(int port)
        {
            lock (listenerGate)
            {
                if (stopping)
                    return false;
                if (listeners.Count > 0 && listenPort == port)
                    return true;
                var listener = new TcpListener(localTest ? IPAddress.Loopback : IPAddress.Any, port);
                try
                {
                    listener.Server.ExclusiveAddressUse = true;
                    listener.Start(12);
                }
                catch (SocketException e)
                {
                    listener.Stop();
                    if (port != 0 && Conflict(e))
                        return false;
                    throw;
                }

                listeners.Add(listener);
                listenPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                Task.Run(() => Serve(listener));
                return true;
            }
        }

        bool BindUdp(int port)
        {
            var socket = new UdpClient(AddressFamily.InterNetwork);
            try
            {
                socket.ExclusiveAddressUse = true;
                socket.EnableBroadcast = true;
                socket.Client.Bind(new IPEndPoint(localTest ? IPAddress.Loopback : IPAddress.Any, port));
                udp = socket;
                DiscoveryPort = port;
                return true;
            }
            catch (SocketException e)
            {
                socket.Close();
                if (Conflict(e))
                    return false;
                throw;
            }
        }

        public void Start()
        {
            if (!BindTcp(preferred))
            {
                Thread.Sleep(140);
                if (!BindTcp(preferred))
                {
                    Thread.Sleep(260);
                    if (!BindTcp(preferred))
                    {
                        BindTcp(0);
                        Notice("默认端口暂时占用，已切换到 " + listenPort + "。手动连接时请包含端口号。");
                    }
                }
            }

            if (localTest && preferred == 0)
                return;
            try
            {
                if (BindUdp(preferred) || BindUdp(preferred + 1))
                {
                    Task.Run((Action)ListenForPeers);
                }
                else
                    Notice("自动发现端口暂时占用，请用窗口左下角的地址手动连接。");
            }
            catch (SocketException)
            {
                Notice("无法启动自动发现，可通过窗口左下角的地址连接。");
            }

            if (!localTest)
                timer = new System.Threading.Timer(s =>
                {
                    if (listenPort != preferred && Interlocked.Increment(ref recoveryTicks) % 5 == 0)
                        TryRestorePort();
                    Announce();
                }, null, 100, 4000);
        }

        internal void TryRestorePort()
        {
            if (stopping || preferred == 0 || listenPort == preferred)
                return;
            // Keep the secondary listener until exit for peers with a cached address.
            try
            {
                if (BindTcp(preferred))
                    Notice("默认端口已恢复。");
            }
            catch (SocketException)
            {
            }
        }

        public void Dispose()
        {
            stopping = true;
            if (timer != null)
                timer.Dispose();
            if (udp != null)
                udp.Close();
            lock (listenerGate)
            {
                foreach (var listener in listeners)
                    listener.Stop();
                listeners.Clear();
            }
        }

        static uint Number(IPAddress ip)
        {
            return BitConverter.ToUInt32(ip.GetAddressBytes(), 0);
        }

        static IEnumerable<UnicastIPAddressInformation> Interfaces()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel).OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any()).SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && u.IPv4Mask != null && Number(u.IPv4Mask) != 0).ToArray();
            }
            catch
            {
                return new UnicastIPAddressInformation[0];
            }
        }

        public static string[] Addresses()
        {
            return Interfaces().Select(u => u.Address.ToString()).Distinct().ToArray();
        }

        bool Allowed(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            if (localTest)
                return IPAddress.IsLoopback(ip);
            if (IPAddress.IsLoopback(ip) || ip.GetAddressBytes()[0] >= 224 || ip.Equals(IPAddress.Any))
                return false;
            var all = Interfaces().ToArray();
            return !all.Any(n => n.Address.Equals(ip)) && all.Any(n => ((Number(ip) ^ Number(n.Address)) & Number(n.IPv4Mask)) == 0);
        }

        internal byte[] Beacon()
        {
            int port = listenPort;
            string prefix = port == Port ? "LK1|" + Me.Pin + "|" : "LK2|" + Me.Pin + "|" + port + "|";
            return Encoding.UTF8.GetBytes(prefix + Identity.Clean(Me.Pref.Name));
        }

        public void Announce()
        {
            if (!Online || udp == null || Me.Pref.Mode != "nearby" || localTest)
                return;
            var b = Beacon();
            foreach (var n in Interfaces())
                try
                {
                    var dest = new IPAddress(BitConverter.GetBytes(Number(n.Address) | ~Number(n.IPv4Mask)));
                    if (!dest.Equals(n.Address))
                    {
                        udp.Send(b, b.Length, new IPEndPoint(dest, Port));
                        udp.Send(b, b.Length, new IPEndPoint(dest, Port + 1));
                    }
                }
                catch
                {
                }
        }

        public static Peer ParseBeacon(byte[] msg, string address)
        {
            if (msg.Length < 70 || msg.Length > 256)
                return null;
            var body = Encoding.UTF8.GetString(msg);
            bool v2 = body.StartsWith("LK2|", StringComparison.Ordinal);
            var parts = body.Split(new[] { '|' }, v2 ? 4 : 3);
            if (parts.Length != (v2 ? 4 : 3) || (!v2 && parts[0] != "LK1") || parts[1].Length != 64 || !parts[1].All(Uri.IsHexDigit))
                return null;
            int port = Port;
            if (v2 && (!Int32.TryParse(parts[2], out port) || port < 1024 || port > 65535))
                return null;
            return new Peer
            {
                Pin = parts[1],
                Name = Identity.Clean(parts[v2 ? 3 : 2]),
                IP = address,
                Port = port
            };
        }

        void ListenForPeers()
        {
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (!stopping)
                try
                {
                    byte[] msg = udp.Receive(ref from);
                    if (from.Port != Port && from.Port != Port + 1)
                        continue;
                    var peer = ParseBeacon(msg, from.Address.ToString());
                    if (peer != null && peer.Pin != Me.Pin && Me.CanContact(peer.Pin) && Allowed(from.Address))
                        Found(peer);
                }
                catch
                {
                    if (!stopping)
                        Thread.Sleep(250);
                }
        }

        void Serve(TcpListener server)
        {
            while (!stopping)
                try
                {
                    var c = server.AcceptTcpClient();
                    if (!slots.Wait(0))
                    {
                        c.Close();
                        continue;
                    }

                    Task.Run(delegate
                    {
                        try
                        {
                            using (c)
                                Handle(c);
                        }
                        catch
                        {
                        }
                        finally
                        {
                            slots.Release();
                        }
                    });
                }
                catch
                {
                    if (!stopping)
                        Thread.Sleep(250);
                }
        }

        static byte[] RandomBytes()
        {
            byte[] bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            return bytes;
        }

        static byte[] Hash(params byte[][] fields)
        {
            using (var h = SHA256.Create())
                return h.ComputeHash(fields.SelectMany(f => f).ToArray());
        }

        // Commit before revealing the random contributions. Compare the short string on both screens.
        static string Code(string a, string b, byte[] first, byte[] second)
        {
            var h = Hash(Encoding.ASCII.GetBytes("LK1/verify/" + a + b), first, second);
            return (BitConverter.ToUInt32(h, 0) % 100000000U).ToString("D8").Insert(4, "  ");
        }

        static bool HasCert(X509Certificate cert)
        {
            if (cert == null)
                return false;
            using (var c = new X509Certificate2(cert))
                return c.NotBefore <= DateTime.Now && c.NotAfter >= DateTime.Now;
        }

        void Handle(TcpClient c)
        {
            var address = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
            if (!Online || !Allowed(address))
                return;
            c.NoDelay = true;
            c.ReceiveTimeout = c.SendTimeout = 10000;
            using (var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) => HasCert(cert)))
            {
                ssl.AuthenticateAsServer(Me.Cert, true, SslProtocols.Tls12, false);
                if (!ssl.IsMutuallyAuthenticated || !ssl.IsEncrypted)
                    return;
                var pin = Identity.Fingerprint(ssl.RemoteCertificate);
                if (pin == Me.Pin)
                    return;
                var w = new Wire(ssl);
                if (w.Read(16) != "LK1")
                    return;
                string op = w.Read(16);
                var peer = new Peer
                {
                    Pin = pin,
                    Name = Identity.Clean(w.Read()),
                    IP = address.ToString()
                };
                // Advertise the return port even without UDP, e.g. when both sides use manual discovery.
                int returnPort;
                if (!Int32.TryParse(w.Read(5), out returnPort) || returnPort < 1024 || returnPort > 65535)
                    return;
                peer.Port = returnPort;
                if (!Me.CanContact(pin))
                    return;
                w.Write(Identity.Clean(Me.Pref.Name));
                if (op == "hello")
                {
                    Found(peer);
                    return;
                }

                if (op == "pair")
                {
                    if (!Visible())
                    {
                        w.Write("LOCKED");
                        return;
                    }

                    if (!prompting.Wait(0))
                    {
                        w.Write("BUSY");
                        return;
                    }

                    try
                    {
                        w.Write("PAIR");
                        var commitment = w.Take(32);
                        var b = RandomBytes();
                        w.Put(b);
                        var a = w.Take(32);
                        if (!Hash(a).SequenceEqual(commitment))
                            return;
                        c.ReceiveTimeout = 110000;
                        if (!Match(peer, Code(pin, Me.Pin, a, b)))
                        {
                            w.Write("NO");
                            return;
                        }

                        w.Expect("YES");
                        Me.Trust(peer);
                        w.Write("PAIRED");
                        Found(peer);
                        Notice("已与 " + peer.Name + " 配对。文件自动接收可在设置中开启。");
                    }
                    finally
                    {
                        prompting.Release();
                    }

                    return;
                }

                if (op != "send")
                    return;
                var known = Me.Find(pin);
                if (known != null)
                    peer.Name = known.Name;
                Found(peer);
                w.Write("OFFER");
                var t = new Transfer
                {
                    Peer = peer,
                    Incoming = true,
                    Data = w.Offer(),
                    CancelConnection = c.Close
                };
                bool fileDirect = t.Data.Kind == "files" && Me.DirectFilesWith(pin);
                if (!fileDirect)
                {
                    if (!prompting.Wait(60000))
                    {
                        w.Write("BUSY");
                        return;
                    }

                    try
                    {
                        if (stopping || !Me.CanContact(pin) || c.Client.Poll(0, SelectMode.SelectRead))
                            return;
                        if (!Accept(t))
                        {
                            w.Write("NO");
                            return;
                        }
                    }
                    finally
                    {
                        prompting.Release();
                    }
                }

                if (!Me.CanContact(pin) || fileDirect && !Me.DirectFilesWith(pin))
                {
                    w.Write("UNKNOWN");
                    return;
                }

                c.ReceiveTimeout = c.SendTimeout = 65000;
                Begin(t);
                try
                {
                    w.Receive(t, Me.Pref.Folder);
                    End(t, null);
                }
                catch (Exception e)
                {
                    End(t, e);
                }
            }
        }

        public Peer Probe(string ip, int port = Port)
        {
            int split = ip.IndexOf(':');
            if (split >= 0)
            {
                if (!Int32.TryParse(ip.Substring(split + 1), out port) || port < 1024 || port > 65535)
                    throw new IOException("连接端口无效，请复制对方窗口左下角的完整地址。");
                ip = ip.Substring(0, split);
            }

            return Connect(new Peer { IP = ip, Port = port }, "hello", null);
        }

        public Peer Pair(Peer p)
        {
            return Connect(p, "pair", null);
        }

        public void Send(Transfer t)
        {
            if (!Me.CanContact(t.Peer.Pin))
                throw new IOException("当前可见范围不允许发送到这台设备。");
            Connect(t.Peer, "send", t);
        }

        Peer Connect(Peer target, string op, Transfer t)
        {
            if (!Online)
                throw new IOException("当前已暂停收发，请先恢复可见。");
            IPAddress addr;
            if (!IPAddress.TryParse(target.IP, out addr) || !Allowed(addr))
                throw new IOException("请输入同一局域网内另一台电脑的 IPv4 地址。");
            using (var c = new TcpClient(AddressFamily.InterNetwork))
            {
                if (t != null)
                {
                    t.CancelConnection = c.Close;
                    if (t.Cancelled)
                        throw new OperationCanceledException();
                }

                var ar = c.BeginConnect(addr, target.Port, null, null);
                using (var wait = ar.AsyncWaitHandle)
                    if (!wait.WaitOne(4500))
                        throw new IOException("连接超时，请检查对方是否已打开纸鸢快传，以及专用网络防火墙权限。");
                c.EndConnect(ar);
                c.NoDelay = true;
                c.ReceiveTimeout = c.SendTimeout = 12000;
                using (var ssl = new SslStream(c.GetStream(), false, (s, cert, chain, errors) => HasCert(cert) && (op == "hello" || Identity.Fingerprint(cert) == target.Pin), (s, h, local, remote, issuers) => Me.Cert))
                {
                    ssl.AuthenticateAsClient("lankite-" + target.IP, new X509CertificateCollection(new[] { Me.Cert }), SslProtocols.Tls12, false);
                    if (!ssl.IsMutuallyAuthenticated || !ssl.IsEncrypted)
                        throw new AuthenticationException();
                    string pin = Identity.Fingerprint(ssl.RemoteCertificate);
                    if (pin == Me.Pin || !Me.CanContact(pin) || (op != "hello" && pin != target.Pin))
                        throw new AuthenticationException("设备身份不匹配。");
                    var w = new Wire(ssl);
                    w.Write("LK1");
                    w.Write(op);
                    w.Write(Identity.Clean(Me.Pref.Name));
                    w.Write(ListenPort.ToString());
                    var p = new Peer
                    {
                        Pin = pin,
                        Name = Identity.Clean(w.Read()),
                        IP = target.IP,
                        Port = target.Port
                    };
                    if (!Me.CanContact(pin))
                        throw new IOException("当前可见范围不允许连接此设备。");
                    if (op == "pair")
                    {
                        w.Expect("PAIR");
                        var a = RandomBytes();
                        w.Put(Hash(a));
                        var b = w.Take(32);
                        w.Put(a);
                        if (!Match(p, Code(Me.Pin, pin, a, b)))
                        {
                            w.Write("NO");
                            throw new IOException("已取消配对。");
                        }

                        c.ReceiveTimeout = 110000;
                        w.Write("YES");
                        w.Expect("PAIRED");
                        Me.Trust(p);
                    }
                    else if (op == "send")
                    {
                        w.Expect("OFFER");
                        c.ReceiveTimeout = 155000;
                        c.SendTimeout = 65000;
                        w.Send(t);
                    }

                    Found(p);
                    return p;
                }
            }
        }
    }
}
