using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LanKite;

namespace LanKite
{
    public partial class Desktop
    {
        // Exercise the production click path without opening an Explorer window in the test suite.
        public Button TestMissingLocation(string missingPath)
        {
            var button = ButtonOf("查看位置", "Link");
            button.Click += (s, e) => Explore(missingPath, true, button);
            for (int i = 0; i < 12; i++)
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (openingFolders.Count != 1 || openingFolders.Values.Single().Next != null)
                throw new Exception("Repeated requests were not coalesced");
            return button;
        }

        public void TestWelcome()
        {
            Welcome(true);
        }

        public void TestBatch(string path)
        {
            Prepare(new[] { path });
        }

        public void TestSelect()
        {
            ToggleAll();
        }

        public int SelectedCount
        {
            get
            {
                return Selected().Length;
            }
        }

        public int FinishedCount
        {
            get
            {
                return rows.Count(x => x.Finished);
            }
        }

        public int FailureCount
        {
            get
            {
                return rows.Count(x => x.Failed);
            }
        }

        public void TestRetry()
        {
            var r = rows.Single(x => x.Failed);
            ((Button)r.Panel.Children.OfType<Button>().Single(x => (string)x.Content == "重试")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        public void MakeDemo()
        {
            peers.Clear();
            recipients.Clear();
            var names = new[]
            {
                "方怡",
                "小林 · 设计",
                "晓航",
                "陈默"
            };
            for (int i = 0; i < names.Length; i++)
            {
                var p = new Peer
                {
                    Name = names[i],
                    Pin = new string ("ABCD"[i], 64),
                    IP = "192.168.1." + (20 + i)
                };
                if (i != 2)
                    recipients.Add(p.Pin);
                if (i == 1)
                    id.Pref.Contacts.Add(new Known { Name = p.Name, Pin = p.Pin });
                Found(p);
            }

            ClearFinished();
            El<Border>("Toast").Visibility = Visibility.Collapsed;
            foreach (var p in Selected().Reverse())
            {
                var parcel = new Parcel
                {
                    Title = "春季分享会 · 会议资料.zip",
                    Kind = "files",
                    Size = 186122240,
                    Count = 1
                };
                var t = new Transfer
                {
                    Peer = p,
                    Data = parcel,
                    State = "发送中",
                    Done = p.Name == "方怡" ? 127827968 : 73400320
                };
                AddTransfer(t);
                if (p.Name == "陈默")
                    Finish(t, null);
            }

            LocalInfo("192.168.1.18");
            RefreshProgress();
        }
    }
}

class KiteTests
{
    static void Check(bool ok, string title)
    {
        if (!ok)
            throw new Exception("FAIL " + title);
        Console.WriteLine("PASS " + title);
    }

    static void Reject(Action call, string title)
    {
        try
        {
            call();
        }
        catch
        {
            Check(true, title);
            return;
        }

        throw new Exception("FAIL " + title);
    }

    static void Render(Window w, string name)
    {
        w.UpdateLayout();
        var root = (FrameworkElement)w.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth), (int)Math.Ceiling(w.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create("bin/" + name + ".png"))
            png.Save(f);
    }

    static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var item in Tree(VisualTreeHelper.GetChild(root, i)))
                yield return item;
    }

    static void Send(Network a, Peer p, Parcel data)
    {
        a.Send(new Transfer { Data = data, Peer = p });
    }

    static void CheckDiscovery(Network sender, Identity receiver)
    {
        // Loopback only. Never announce test identities to an actual LAN.
        using (var socket = new UdpClient(AddressFamily.InterNetwork))
        using (var listener = new Network(receiver, true, Network.Port))
        using (var received = new ManualResetEvent(false))
        {
            socket.ExclusiveAddressUse = true;
            try
            {
                socket.Client.Bind(new IPEndPoint(IPAddress.Loopback, Network.Port + 1));
            }
            catch (SocketException)
            {
                Console.WriteLine("SKIP discovery port already in use");
                return;
            }
            listener.Found = peer =>
            {
                if (peer.Pin == sender.Me.Pin && peer.Port == sender.ListenPort && peer.IP == "127.0.0.1")
                    received.Set();
            };
            listener.Start();
            if (listener.DiscoveryPort == 0)
            {
                Console.WriteLine("SKIP discovery listener already in use");
                return;
            }
            var message = sender.Beacon();
            socket.Send(message, message.Length, new IPEndPoint(IPAddress.Loopback, listener.DiscoveryPort));
            Check(received.WaitOne(4000), "UDP discovery delivered on loopback");
        }
    }

    static void Core(Identity[] ids, Network[] nets, string root)
    {
        var a = nets[0];
        var b = nets[1];
        var c = nets[2];
        CheckDiscovery(a, b.Me);
        var p = a.Probe("127.0.0.1", b.ListenPort);
        var q = c.Probe("127.0.0.1", b.ListenPort);
        Check(p.Pin == b.Me.Pin && p.Name == b.Me.Pref.Name, "manual address and identity");
        Check(Network.ParseBeacon(c.Beacon(), "127.0.0.1").Port == c.ListenPort, "discovery includes listening port");
        Check(Network.ParseBeacon(System.Text.Encoding.UTF8.GetBytes("OTHER|" + ids[0].Pin + "|demo"), "127.0.0.1") == null, "ignore foreign discovery packets");
        var message = Parcel.Message("纸鸢 · Hello\n临时消息");
        Reject(() => Send(a, p, message), "no permission by default");
        Transfer receipt = null;
        b.Accept = t => true;
        b.End = (t, e) => receipt = t;
        Send(a, p, message);
        Check(SpinWait.SpinUntil(() => receipt != null, 3000) && receipt.Data.Text == message.Text && b.Me.All().Length == 0, "one-time message creates no trust");
        int prompts = 0, active = 0, overlap = 0;
        b.Accept = t =>
        {
            if (Interlocked.Increment(ref active) > 1)
                overlap++;
            Interlocked.Increment(ref prompts);
            Thread.Sleep(170);
            Interlocked.Decrement(ref active);
            return true;
        };
        Task.WaitAll(Task.Run(() => Send(a, p, message.ForRecipient())), Task.Run(() => Send(c, q, message.ForRecipient())));
        Check(prompts == 2 && overlap == 0, "two concurrent senders, two separate consent prompts");
        b.Me.Block(a.Me.Pin);
        Reject(() => Send(a, p, message), "block a device");
        b.Me.Unblock(a.Me.Pin);
        b.Me.Pref.Mode = "trusted";
        Reject(() => Send(a, p, message), "paired only rejects unknown peer");
        b.Me.Pref.Mode = "nearby";
        b.Visible = () => true;
        string code1 = null, code2 = null;
        a.Match = (peer, code) =>
        {
            code1 = code;
            return true;
        };
        b.Match = (peer, code) =>
        {
            code2 = code;
            return true;
        };
        a.Pair(p);
        Check(code1 == code2 && code1 != null && a.Me.Find(b.Me.Pin) != null && b.Me.Find(a.Me.Pin) != null, "paired matching short code");
        b.Me.Pref.Mode = "trusted";
        b.Accept = t => false;
        var dir = Directory.CreateDirectory(Path.Combine(root, "测试资料")).FullName;
        var bytes = new byte[920000];
        new Random(89).NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(dir, "数据.bin"), bytes);
        Directory.CreateDirectory(Path.Combine(dir, "空文件夹"));
        var folder = Parcel.Files(new[] { dir });
        Reject(() => Send(a, p, folder), "pairing alone does not authorize files");
        b.Me.SetDirectFiles(a.Me.Pin, true);
        b.Me.Save();
        receipt = null;
        Send(a, p, folder);
        Check(SpinWait.SpinUntil(() => receipt != null, 3000) && File.ReadAllBytes(Path.Combine(receipt.Data.Location, "数据.bin")).SequenceEqual(bytes) && Directory.Exists(Path.Combine(receipt.Data.Location, "空文件夹")), "per-device direct nested folder");
        Reject(() => Send(a, p, message), "file permission never grants text permission");
        b.Me.Pref.Mode = "hidden";
        Reject(() => Send(a, p, folder), "pause prevents new transfers");
        b.Me.Pref.Mode = "nearby";
        b.Me.Forget(a.Me.Pin);
        a.Me.Forget(b.Me.Pin);
        Reject(() => Send(a, p, folder), "unpairing revokes direct receipt");
        var bad = Parcel.Files(new[] { dir });
        bad.Items[0].Name = "../escape";
        b.Accept = t => true;
        Reject(() => Send(a, p, bad), "reject unsafe incoming path");
        Check(!Directory.Exists(Path.Combine(b.Me.Pref.Folder, "escape")), "no file outside staging");
        var misleading = Parcel.Files(new[] { dir });
        misleading.Title = "wrong.txt";
        Reject(() => Send(a, p, misleading), "declared name must match actual transmitted content");
        var named = Path.Combine(root, "海报 🪁.txt");
        File.WriteAllText(named, "Hello");
        Send(a, p, Parcel.Files(new[] { named }));
        Send(a, p, Parcel.Files(new[] { named }));
        Check(Directory.GetFiles(b.Me.Pref.Folder, "海报*.txt").Length == 2, "non-BMP names and collision-safe saving");
        var screenshot = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        Send(a, p, Parcel.Picture(screenshot));
        Check(File.ReadAllBytes(Directory.GetFiles(b.Me.Pref.Folder, "*.png").Single()).SequenceEqual(screenshot), "clipboard PNG transfer");
        var batch = Parcel.Files(new[] { dir, named });
        Send(a, p, batch);
        Check(Directory.GetDirectories(b.Me.Pref.Folder, "纸鸢快传 *").Length == 1, "multiple roots in one transfer");
        foreach (var path in new[]
        {
            "../x",
            "C:/test",
            "NUL.txt",
            "sub\\name",
            "x:stream",
            "x/../z",
            "/root",
            "a//b"
        }

        )
            Reject(() => Parcel.ValidatePath(path), "disallow " + path);
        var busy = new TcpListener(IPAddress.Loopback, 0);
        busy.Server.ExclusiveAddressUse = true;
        busy.Start();
        try
        {
            int port = ((IPEndPoint)busy.LocalEndpoint).Port;
            using (var service = new Network(c.Me, true, port))
            {
                service.Start();
                Check(service.ListenPort != port && a.Probe("127.0.0.1:" + service.ListenPort).Pin == c.Me.Pin, "fallback when preferred port is busy");
                busy.Stop();
                service.TryRestorePort();
                Check(service.ListenPort == port, "restore preferred port");
            }
        }
        finally
        {
            busy.Stop();
        }
    }

    static void Ui(Identity[] ids, Network[] nets, string root)
    {
        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
        var person = new Identity(Path.Combine(root, "first-start"));
        person.Pref.Name = "晴川";
        person.Pref.Folder = Path.Combine(root, "inbox");
        Check(!person.Pref.Welcomed && !person.CanContact(ids[0].Pin), "no sharing before first run");
        using (var desktop = new Desktop(person, true))
        {
            var w = desktop.W;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Top = -25000;
            w.Left = -25000;
            w.ShowInTaskbar = false;
            w.ShowActivated = false;
            w.Show();
            var file = Path.Combine(root, "团队资料.bin");
            var data = new byte[1400000];
            new Random(111).NextBytes(data);
            File.WriteAllBytes(file, data);
            var peers = new List<Peer>();
            for (int i = 1; i < nets.Length; i++)
            {
                int index = i;
                nets[i].Accept = t => index != 3;
                nets[i].End = (t, e) =>
                {
                };
                peers.Add(nets[0].Probe("127.0.0.1", nets[i].ListenPort));
            }

            Button missingButton = null;
            int stage = 0, count = 0;
            var clock = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            var clicked = new HashSet<Window>();
            Exception failure = null;
            bool passed = false;
            clock.Tick += (s, e) =>
            {
                try
                {
                    if (++count > 500)
                        throw new Exception("UI timeout " + stage + " / " + desktop.El<TextBlock>("ToastText").Text);
                    var dlg = w.OwnedWindows.OfType<Window>().FirstOrDefault(x => x.IsVisible && !clicked.Contains(x));
                    if (dlg != null)
                    {
                        if (dlg.Title == "欢迎使用纸鸢快传" && !((Button)dlg.FindName("Refresh")).IsEnabled && count < 45)
                            return;
                        clicked.Add(dlg);
                        var elements = Tree(dlg).ToArray();
                        var ok = elements.OfType<Button>().Single(x => new[] { "开始使用", "群发给 5 台", "发送", "保存", "知道了" }.Contains(x.Content as string));
                        if (dlg.Title == "欢迎使用纸鸢快传")
                        {
                            foreach (var label in elements.OfType<TextBlock>())
                            {
                                if (label.Text == person.Pref.Folder)
                                    label.Text = @"D:\我的文件\纸鸢快传";
                                if (label.Text.EndsWith(".exe"))
                                    label.Text = @"D:\应用\LanKite\LanKite.exe";
                            }

                            var nick = (TextBox)dlg.FindName("Nick");
                            var share = (CheckBox)dlg.FindName("Share");
                            var path = (TextBlock)dlg.FindName("InboxPath");
                            var scroll = (ScrollViewer)dlg.FindName("PageScroll");
                            Render(dlg, "welcome");
                            Check(scroll.ScrollableHeight < 1 || dlg.Height < 542, "welcome fits without scrolling");
                            nick.Text = "   ";
                            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Check(((TextBlock)dlg.FindName("NickError")).IsVisible && !person.Pref.Welcomed, "blank nickname rejected");
                            nick.Text = "晴川";
                            share.IsChecked = false;
                            ((Button)dlg.FindName("Help")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            dlg.UpdateLayout();
                            Check(dlg.Title == "连接帮助" && ((Button)dlg.FindName("OpenFirewall")).IsVisible, "network help is available on demand");
                            Render(dlg, "connection");
                            ((Expander)dlg.FindName("PermissionTips")).IsExpanded = true;
                            dlg.UpdateLayout();
                            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Check(nick.Text == "晴川" && share.IsChecked == false && path.Text == @"D:\我的文件\纸鸢快传" && dlg.Title == "欢迎使用纸鸢快传", "back from help preserves edits");
                            share.IsChecked = true;
                            dlg.UpdateLayout();
                            foreach (var label in elements.OfType<TextBlock>())
                                if (label.Text == @"D:\我的文件\纸鸢快传")
                                    label.Text = person.Pref.Folder;
                        }

                        Console.WriteLine("UI " + dlg.Title + " " + ok.Content);
                        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        return;
                    }

                    if (stage == 0)
                    {
                        stage = 1;
                        w.Dispatcher.BeginInvoke((Action)desktop.TestWelcome);
                        return;
                    }

                    if (stage == 1 && person.Pref.Welcomed)
                    {
                        Check(new Identity(person.Root).Pref.Welcomed, "first-run choices persisted");
                        foreach (var p in peers)
                        {
                            p.Seen = DateTime.UtcNow;
                            desktop.Found(p);
                        }

                        desktop.TestSelect();
                        Check(desktop.SelectedCount == 5, "select all in WPF");
                        stage = 2;
                        desktop.TestBatch(file);
                        return;
                    }

                    if (stage == 2 && desktop.FinishedCount == 5)
                    {
                        Check(desktop.FailureCount == 1 && desktop.SelectedCount == 0, "five recipients, one refusal, other four succeed; selection cleared");
                        nets[3].Accept = t => true;
                        stage = 3;
                        foreach (var p in peers)
                        {
                            p.Seen = DateTime.UtcNow;
                            desktop.Found(p);
                        }

                        w.Dispatcher.BeginInvoke((Action)desktop.TestRetry);
                        return;
                    }

                    if (stage == 3 && desktop.FinishedCount == 6)
                    {
                        foreach (var id in ids.Skip(1))
                        {
                            var files = Directory.GetFiles(id.Pref.Folder, "团队资料*.bin");
                            Check(files.Length == 1 && File.ReadAllBytes(files[0]).SequenceEqual(data), "exactly one verified copy at " + id.Pref.Name);
                        }

                        stage = 4;
                        desktop.MakeDemo();
                        return;
                    }

                    if (stage == 4)
                    {
                        Render(w, "multicast");
                        w.Width = 838;
                        w.Height = 570;
                        stage = 5;
                        return;
                    }

                    if (stage == 5)
                    {
                        Render(w, "compact");
                        missingButton = desktop.TestMissingLocation(Path.Combine(root, "missing item, 已移走.txt"));
                        Check(!missingButton.IsEnabled && (string)missingButton.Content == "定位中…", "immediate location feedback and duplicate suppression");
                        stage = 6;
                        return;
                    }

                    if (stage == 6 && missingButton.IsEnabled)
                    {
                        Check((string)missingButton.Content == "查看位置" && desktop.El<TextBlock>("ToastText").Text.Contains("移动或删除"), "missing file restores location button");
                        passed = true;
                        clock.Stop();
                        app.Shutdown();
                        return;
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                    clock.Stop();
                    app.Shutdown();
                }
            };
            clock.Start();
            app.Run();
            if (failure != null)
                throw failure;
            Check(passed, "onboarding, batch and retry controls");
        }
    }

    [STAThread]
    static int Main()
    {
        string root = Path.GetFullPath("bin/test-" + Guid.NewGuid().ToString("N").Substring(0, 10));
        var clients = new List<Network>();
        try
        {
            for (int i = 0; i < 6; i++)
            {
                var id = new Identity(Path.Combine(root, "device" + i));
                id.Pref.Welcomed = true;
                id.Pref.Name = "测试设备" + i;
                id.Pref.Folder = Path.Combine(id.Root, "inbox");
                var net = new Network(id, true);
                net.Start();
                clients.Add(net);
            }

            var ids = clients.Select(n => n.Me).ToArray();
            Core(ids, clients.ToArray(), root);
            Ui(ids, clients.ToArray(), root);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            foreach (var client in clients)
                client.Dispose();
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
