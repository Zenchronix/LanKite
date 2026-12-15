using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("纸鸢快传 LanKite")]
[assembly: AssemblyProduct("LanKite")]
namespace LanKite
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            bool first;
            using (var single = new Mutex(true, @"Local\LanKite_A54F3DE1", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\LanKite_Open_A54F3DE1"))
            {
                if (!first)
                {
                    show.Set();
                    return;
                }

                try
                {
                    var app = new Application
                    {
                        ShutdownMode = ShutdownMode.OnMainWindowClose
                    };
                    var id = new Identity(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanKite"));
                    var view = new Desktop(id);
                    app.MainWindow = view.W;
                    app.DispatcherUnhandledException += (s, e) =>
                    {
                        e.Handled = true;
                        view.Alert(Desktop.Explain(e.Exception));
                    };
                    var waiter = ThreadPool.RegisterWaitForSingleObject(show, (o, timeout) => view.Post(view.Restore), null, -1, false);
                    try
                    {
                        app.Run(view.W);
                    }
                    finally
                    {
                        waiter.Unregister(null);
                        view.Dispose();
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show("无法启动纸鸢快传。\n" + e.GetBaseException().Message, "纸鸢快传", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
    }

    public partial class Desktop : IDisposable
    {
        public readonly Window W;
        readonly Identity id;
        readonly Network net;
        readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
        readonly HashSet<string> manual = new HashSet<string>();
        readonly HashSet<string> recipients = new HashSet<string>();
        string addresses = "", listKey = "";
        bool disposed, busy, loaded, connected;
        Parcel pending;
        Forms.NotifyIcon tray;
        readonly DispatcherTimer pulse = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(260)
        };
        readonly DispatcherTimer toastTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(3700)
        };
        int ticks;
        public static object Resource(string file)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
                return XamlReader.Load(stream);
        }

        public T El<T>(string name)
            where T : class
        {
            return (T)W.FindName(name);
        }

        Button B(string name)
        {
            return El<Button>(name);
        }

        TextBlock T(string name)
        {
            return El<TextBlock>(name);
        }

        void On(string name, Action action)
        {
            B(name).Click += (s, e) => action();
        }

        static Brush ColorOf(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        public static string Explain(Exception ex)
        {
            if (ex is System.Net.Sockets.SocketException)
                return "无法连接，请检查对方是否在线、两台电脑是否在同一网络，以及防火墙是否允许纸鸢快传。";
            if (ex is System.Security.Authentication.AuthenticationException)
                return "无法验证设备身份。请核对两台电脑的时间和已配对设备。";
            if (ex is PathTooLongException)
                return "文件路径太长，请缩短文件名或换一个较短的接收路径。";
            if (ex is UnauthorizedAccessException)
                return "没有读写权限，请检查文件权限或更换接收位置。";
            if (ex is OperationCanceledException)
                return "操作已取消。";
            return ex.Message.Length > 230 ? ex.Message.Substring(0, 230) + "…" : ex.Message;
        }

        public void Post(Action a)
        {
            if (!disposed && !W.Dispatcher.HasShutdownStarted)
                W.Dispatcher.BeginInvoke(a);
        }

        public Desktop(Identity identity, bool preview = false)
        {
            id = identity;
            net = new Network(id, preview);
            W = (Window)Resource("Main.xaml");
            var logo = (FrameworkElement)Resource("Brand.xaml");
            logo.Width = 32;
            logo.Height = 32;
            El<ContentControl>("Brand").Content = logo;
            W.Width = Math.Min(W.Width, SystemParameters.WorkArea.Width - 20);
            W.Height = Math.Min(W.Height, SystemParameters.WorkArea.Height - 20);
            On("Min", () => W.WindowState = WindowState.Minimized);
            On("Max", () => W.WindowState = W.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
            W.StateChanged += (s, e) =>
            {
                bool max = W.WindowState == WindowState.Maximized;
                B("Max").Content = max ? "\uE923" : "\uE922";
                El<Grid>("Root").Margin = new Thickness(max ? 7 : 0);
            };
            On("HideApp", Hide);
            On("Inbox", OpenInbox);
            On("Setup", Settings);
            On("Guide", () => Welcome(false));
            On("Manage", Manage);
            On("VisibilityMode", VisibilitySettings);
            On("SelectAll", ToggleAll);
            UpdateMode();
            On("Files", PickFiles);
            On("DropClick", () =>
            {
                if (pending != null)
                    Present(pending);
                else
                    PickFiles();
            });
            On("Folder", PickFolder);
            On("Write", Compose);
            On("Paste", () => Paste());
            On("Clear", ClearFinished);
            On("Refresh", () =>
            {
                NetInfo();
                UpdatePeers(true);
                RefreshManual();
                Task.Run((Action)net.Announce);
                Alert("正在重新查找附近的电脑…");
            });
            On("CopyIP", () =>
            {
                if (addresses.Length > 0)
                {
                    Clipboard.SetText(addresses.Split(' ')[0]);
                    Alert("已复制本机连接地址");
                }
                else
                    Alert("当前没有可用的局域网地址。");
            });
            On("AddIP", AddByIP);
            SetupDrop(El<Grid>("Landing"), null);
            W.PreviewKeyDown += (s, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V)
                {
                    e.Handled = true;
                    Paste();
                }
                else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O)
                {
                    e.Handled = true;
                    PickFiles();
                }
                else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
                {
                    e.Handled = true;
                    Compose();
                }
                else if (e.Key == Key.Escape && pending != null)
                {
                    pending = null;
                    UpdateHeading();
                    Alert("已移除待发送内容。");
                }
            };
            W.Closing += (s, e) =>
            {
                if (!disposed && tray != null)
                {
                    e.Cancel = true;
                    Post(Hide);
                }
            };
            W.IsVisibleChanged += (s, e) => RefreshTray();
            toastTimer.Tick += (s, e) =>
            {
                toastTimer.Stop();
                El<Border>("Toast").Visibility = Visibility.Collapsed;
            };
            pulse.Tick += (s, e) =>
            {
                if (W.IsVisible)
                    RefreshProgress();
                ticks++;
                if (ticks % 8 == 0)
                {
                    UpdatePeers(false);
                }

                if (ticks % 24 == 0)
                {
                    RefreshManual();
                    NetInfo();
                }
            };
            net.Found = p => Post(() => Found(p));
            net.Visible = () => W.Dispatcher.Invoke(() => W.IsVisible && W.IsEnabled && W.WindowState != WindowState.Minimized && !dialogOpen);
            net.Match = (peer, code) => W.Dispatcher.Invoke(() => PairPrompt(peer, code));
            net.Accept = t => W.Dispatcher.Invoke(() => AcceptPrompt(t));
            net.Begin = t => Post(() => AddTransfer(t));
            net.End = (t, error) => Post(() => Finish(t, error));
            net.Notice = msg => Post(() => Alert(msg));
            UpdatePeers(true);
            RefreshEmpty();
            if (!preview)
                W.Loaded += (s, e) =>
                {
                    if (!loaded)
                    {
                        loaded = true;
                        Initialize();
                    }
                };
        }

        void Initialize()
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开纸鸢快传", null, (s, e) => Restore());
            var hideItem = menu.Items.Add("隐藏到托盘", null, (s, e) => Hide());
            menu.Opening += (s, e) =>
            {
                hideItem.Visible = W.IsVisible;
                hideItem.Enabled = !dialogOpen;
            };
            menu.Items.Add("发送剪贴板", null, (s, e) => Paste());
            menu.Items.Add("打开接收文件夹", null, (s, e) => OpenInbox());
            menu.Items.Add("使用帮助", null, (s, e) =>
            {
                Restore();
                Welcome(false);
            });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出纸鸢快传", null, (s, e) => Exit());
            tray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                Text = "纸鸢快传 LanKite",
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                    Restore();
            };
            tray.BalloonTipClicked += (s, e) => Restore();
            RefreshTray();
            NetInfo();
            B("Files").ToolTip = "Ctrl + O 选择一个或多个文件";
            B("Paste").ToolTip = "Ctrl + V 粘贴并预览";
            B("Write").ToolTip = "Ctrl + N 新建文字";
            if (id.Pref.Welcomed)
                ConnectNow();
            else
                Post(() => Welcome(true));
        }

        void ConnectNow()
        {
            if (connected || disposed)
                return;
            try
            {
                net.Start();
                connected = true;
                NetInfo();
                pulse.Start();
                UpdateMode();
            }
            catch (Exception ex)
            {
                MessageBox.Show(W, "无法启动局域网服务。\n" + ex.Message, "纸鸢快传");
                Exit();
            }
        }

        void RefreshTray()
        {
            if (tray == null || disposed)
                return;
            string label = "纸鸢快传 LanKite · " + (W.IsVisible ? "正在运行" : "后台运行");
            if (tray.Text != label)
                tray.Text = label;
            if (!tray.Visible)
                tray.Visible = true;
        }

        public void Restore()
        {
            if (disposed)
                return;
            W.Show();
            if (W.WindowState == WindowState.Minimized)
                W.WindowState = WindowState.Normal;
            W.Activate();
            RefreshProgress();
            RefreshTray();
            foreach (Window d in W.OwnedWindows)
                if (d.IsVisible)
                    d.Activate();
        }

        bool warned;
        void Hide()
        {
            if (tray == null || disposed || dialogOpen)
                return;
            RefreshTray();
            W.Hide();
            if (!warned)
            {
                warned = true;
                Alert("纸鸢快传已转入后台，仍可收发文件。在任务栏的「显示隐藏的图标」中点击蓝色风筝即可返回。");
            }
        }

        void Exit()
        {
            if (rows.Any(r => !r.Finished) && MessageBox.Show("正在传输，退出会中断任务。确定退出？", "纸鸢快传", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            Dispose();
            W.Close();
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            pulse.Stop();
            toastTimer.Stop();
            foreach (var r in rows.Where(x => !x.Finished))
                r.T.Cancel();
            if (tray != null)
            {
                var menu = tray.ContextMenuStrip;
                var icon = tray.Icon;
                tray.Visible = false;
                tray.Dispose();
                tray = null;
                if (icon != null)
                    icon.Dispose();
                if (menu != null)
                    menu.Dispose();
            }

            net.Dispose();
        }

        public void Alert(string msg)
        {
            if (disposed)
                return;
            T("ToastText").Text = msg;
            El<Border>("Toast").Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Start();
            if (tray != null && (!W.IsVisible || !W.IsActive || W.WindowState == WindowState.Minimized))
                tray.ShowBalloonTip(3000, "纸鸢快传", msg, Forms.ToolTipIcon.Info);
        }

        void OpenInbox()
        {
            try
            {
                Directory.CreateDirectory(id.Pref.Folder);
                Explore(id.Pref.Folder, false);
            }
            catch (Exception e)
            {
                Alert(Explain(e));
            }
        }

        void Explore(string path, bool select)
        {
            try
            {
                if (!Directory.Exists(path) && !File.Exists(path))
                {
                    Alert("文件已移动或删除。");
                    return;
                }

                Process.Start("explorer.exe", (select ? "/select," : "") + "\"" + path + "\"");
            }
            catch (Exception e)
            {
                Alert(Explain(e));
            }
        }

        void NetInfo()
        {
            int port = net.ListenPort;
            string suffix = port > 0 && port != Network.Port ? ":" + port : "";
            LocalInfo(String.Join("  ", Network.Addresses().Select(ip => ip + suffix)));
        }

        public void LocalInfo(string ips)
        {
            addresses = ips;
            T("MyName").Text = id.Pref.Name + "（本机）";
            T("MyName").ToolTip = T("MyName").Text;
            T("MyIP").Text = ips == "" ? "未连接局域网" : ips.Split(' ')[0];
            T("MyIP").ToolTip = ips;
            T("MyIP").FontSize = T("MyIP").Text.Length > 16 ? 11 : 12.5;
            B("CopyIP").ToolTip = ips == "" ? "复制本机连接地址" : "复制 " + T("MyIP").Text;
            El<System.Windows.Shapes.Ellipse>("Led").Fill = ColorOf(ips == "" ? "#A3AFBF" : "#12BA86");
            T("Looking").Text = !net.Online ? "已暂停收发" : ips == "" ? "等待连接网络" : "正在查找设备";
        }

        public void Found(Peer p)
        {
            if (!id.CanContact(p.Pin))
                return;
            if (id.Find(p.Pin) == null && peers.Count >= 100 && !peers.ContainsKey(p.Pin))
                return;
            if (p.Port < 1024 || p.Port > 65535)
                return;
            var known = id.Find(p.Pin);
            if (known != null)
                p.Name = known.Name;
            peers[p.Pin] = p;
            UpdatePeers(false);
        }

        Peer[] Selected()
        {
            return peers.Values.Where(p => recipients.Contains(p.Pin) && Available(p)).OrderBy(p => p.Name).ThenBy(p => p.Pin).ToArray();
        }

        bool Available(Peer p)
        {
            return id.CanContact(p.Pin) && DateTime.UtcNow - p.Seen < TimeSpan.FromSeconds(16);
        }

        void ToggleAll()
        {
            if (busy || dialogOpen)
                return;
            bool clear = recipients.Count == peers.Count;
            recipients.Clear();
            if (!clear)
                foreach (var p in peers.Values.Where(Available))
                    recipients.Add(p.Pin);
            UpdatePeers(true);
        }

        public void UpdatePeers(bool force)
        {
            foreach (var p in peers.Values.Where(v => !Available(v)).ToArray())
            {
                peers.Remove(p.Pin);
                if (recipients.Remove(p.Pin))
                    Alert(p.Name + " 已离线，已取消选择。");
            }

            var sorted = peers.Values.OrderBy(p => id.Find(p.Pin) == null).ThenBy(p => p.Name).ThenBy(p => p.Pin).ToArray();
            var key = String.Join("|", sorted.Select(p => p.Pin + p.Address + p.Name + (id.Find(p.Pin) != null) + recipients.Contains(p.Pin)));
            if (!force && listKey == key)
                return;
            listKey = key;
            var list = El<StackPanel>("Peers");
            list.Children.Clear();
            T("Num").Text = sorted.Length.ToString();
            B("SelectAll").Visibility = sorted.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            B("SelectAll").Content = recipients.Count == sorted.Length ? "清空" : "全选";
            El<StackPanel>("Searching").Visibility = sorted.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var p in sorted)
                list.Children.Add(PeerButton(p));
            UpdateHeading();
        }

        void UpdateHeading()
        {
            var chosen = Selected();
            T("Heading").Text = chosen.Length == 0 ? "选择收件人" : chosen.Length == 1 ? "发送给 " + chosen[0].Name : "已选择 " + chosen.Length + " 台设备";
            T("Heading").ToolTip = String.Join("、", chosen.Select(p => p.Name));
            T("DropText").Text = pending == null ? "拖入文件或文件夹" : "已准备  ·  " + Short(pending.Title, 22);
            T("Hint").Text = pending == null ? (chosen.Length == 0 ? "在左侧勾选一人或多人，也可以先放入文件" : "可按 Ctrl + V 粘贴文字、截图或文件") : pending.Summary + "   ·   " + (chosen.Length == 0 ? "请先勾选左侧设备" : "点击这里确认发送") + "   ·   Esc 移除";
        }

        Button PeerButton(Peer p)
        {
            bool trusted = id.Find(p.Pin) != null, selected = recipients.Contains(p.Pin);
            var b = ButtonOf("", "Btn");
            b.Height = 69;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Background = ColorOf(selected ? "#E8EFFF" : "#00FFFFFF");
            b.BorderBrush = ColorOf(selected ? "#C8DAFF" : "#00FFFFFF");
            b.Padding = new Thickness(10, 0, 10, 0);
            b.Margin = new Thickness(3, 1, 3, 5);
            var g = Columns(47, -1, 21);
            int hue = (int)(Convert.ToUInt32(p.Pin.Substring(0, 6), 16) % 4);
            var bg = new[]
            {
                "#D8E8FF",
                "#D6F2E9",
                "#E9DFFD",
                "#FFE9D4"
            };
            var fg = new[]
            {
                "#2E62BE",
                "#167E6F",
                "#7753B4",
                "#BD6319"
            };
            var icon = Badge(System.Globalization.StringInfo.GetNextTextElement(p.Name), bg[hue], fg[hue], 36);
            var letter = (TextBlock)icon.Child;
            letter.FontFamily = W.FontFamily;
            letter.FontSize = 15;
            letter.FontWeight = FontWeights.SemiBold;
            icon.CornerRadius = new CornerRadius(18);
            g.Children.Add(icon);
            var st = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center
            };
            st.Children.Add(Label(p.Name, 14, "#202B40", true));
            var status = id.DirectFilesWith(p.Pin) ? "文件直传" : trusted ? "已配对" : "附近";
            st.Children.Add(Label(status + " · " + p.IP, 11.5, "#65718A", false, 4));
            Put(g, st, 1);
            var check = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                BorderBrush = ColorOf(selected ? "#285BE4" : "#B9C3D1"),
                Background = ColorOf(selected ? "#285BE4" : "#FFFFFF")
            };
            if (selected)
            {
                var glyph = Label("\uE73E", 11, "White", true, 0, true);
                glyph.HorizontalAlignment = HorizontalAlignment.Center;
                check.Child = glyph;
            }

            Put(g, check, 2);
            b.Content = g;
            b.ToolTip = p.Name + "  ·  " + p.Address + "  ·  " + p.Pin.Substring(0, 8) + "\n单击多选，拖到此处只发给这台设备。";
            System.Windows.Automation.AutomationProperties.SetName(b, (selected ? "已选择 " : "选择 ") + p.Name + " " + p.IP);
            b.Click += (s, e) =>
            {
                if (dialogOpen || busy || !peers.ContainsKey(p.Pin) || !Available(peers[p.Pin]))
                    return;
                if (!recipients.Remove(p.Pin))
                    recipients.Add(p.Pin);
                UpdatePeers(true);
            };
            SetupDrop(b, p);
            return b;
        }

        async void AddByIP()
        {
            if (busy)
                return;
            string addr = AskIP();
            if (addr == null)
                return;
            busy = true;
            Peer p;
            try
            {
                Alert("正在连接 " + addr + " …");
                p = await Task.Run(() => net.Probe(addr));
                manual.Add(addr);
                Found(p);
            }
            catch (Exception ex)
            {
                Alert(Explain(ex));
                return;
            }
            finally
            {
                busy = false;
            }

            recipients.Add(p.Pin);
            UpdatePeers(true);
            Alert("已选中 " + p.Name + "，可继续添加其他设备。");
        }

        bool probing;
        async void RefreshManual()
        {
            if (!net.Online || probing || manual.Count == 0)
                return;
            probing = true;
            try
            {
                await Task.WhenAll(manual.ToArray().Select(ip => Task.Run(() =>
                {
                    try
                    {
                        net.Probe(ip);
                    }
                    catch
                    {
                    }
                })));
            }
            finally
            {
                probing = false;
            }
        }
    }
}
