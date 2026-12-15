using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LanKite
{
    public partial class Desktop
    {
        static string Short(string s, int n)
        {
            return s.Length <= n ? s : s.Substring(0, n) + "…";
        }

        static Grid Columns(params int[] sizes)
        {
            var g = new Grid();
            foreach (int n in sizes)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = n < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(n) });
            return g;
        }

        static void Put(Grid g, UIElement e, int i)
        {
            Grid.SetColumn(e, i);
            g.Children.Add(e);
        }

        static TextBlock Label(string value, double size = 14, string color = "#1C1F25", bool bold = false, int top = 0, bool glyph = false)
        {
            var t = new TextBlock
            {
                Text = value,
                FontSize = size,
                Foreground = ColorOf(color),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, top, 0, 0)
            };
            if (glyph)
            {
                t.FontFamily = new FontFamily("Segoe MDL2 Assets");
                t.HorizontalAlignment = HorizontalAlignment.Center;
            }

            return t;
        }

        static TextBlock Paragraph(string value, int top = 10)
        {
            var t = Label(value, 13, "#656C76", false, top);
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = 22;
            return t;
        }

        static Border Badge(string glyph, string bg, string fg, int n)
        {
            var b = new Border
            {
                Width = n,
                Height = n,
                CornerRadius = new CornerRadius(10),
                Background = ColorOf(bg),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = Label(glyph, 18, fg, false, 0, true);
            return b;
        }

        Button ButtonOf(string text, string style = "Btn")
        {
            return new Button
            {
                Content = text,
                Style = (Style)W.Resources[style]
            };
        }

        static TextBox Field(string value, bool multi = false)
        {
            return new TextBox
            {
                Text = value,
                FontSize = 14,
                Foreground = ColorOf("#22262B"),
                Padding = new Thickness(9, 7, 9, 7),
                Background = ColorOf("#FAFAFB"),
                BorderBrush = ColorOf("#D8DCE3"),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 9, 0, 0),
                TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
                AcceptsReturn = multi,
                VerticalScrollBarVisibility = multi ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                Height = multi ? 166 : 38
            };
        }

        bool dialogOpen;
        bool Dialog(string title, StackPanel content, string yes, string no = "取消", int limit = 0, Func<bool> validate = null, int width = 450)
        {
            if (dialogOpen || disposed)
                return false;
            dialogOpen = true;
            try
            {
                Restore();
                var d = new Window
                {
                    Title = title,
                    Owner = W,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStyle = WindowStyle.None,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    ShowInTaskbar = false,
                    SizeToContent = SizeToContent.Height,
                    Width = width,
                    Background = Brushes.Transparent,
                    AllowsTransparency = true,
                    FontFamily = W.FontFamily,
                    FontSize = 14,
                    Foreground = W.Foreground,
                    UseLayoutRounding = true
                };
                var panel = new StackPanel
                {
                    Margin = new Thickness(26, 22, 26, 25)
                };
                var bar = Columns(-1, 32);
                var heading = Label(title, 19, "#1C1F25", true);
                heading.MouseLeftButtonDown += (s, e) => d.DragMove();
                bar.Children.Add(heading);
                var close = ButtonOf("\uE8BB", "Icon");
                close.FontSize = 12;
                close.Click += (s, e) => d.DialogResult = false;
                Put(bar, close, 1);
                panel.Children.Add(bar);
                var scroll = new ScrollViewer
                {
                    Content = content,
                    MaxHeight = Math.Max(200, Math.Min(615, SystemParameters.WorkArea.Height - 205)),
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                panel.Children.Add(scroll);
                var footer = Columns(-1, 105, 10, 135);
                footer.Margin = new Thickness(0, 22, 0, 0);
                var seconds = Label("", 12, "#737A85");
                footer.Children.Add(seconds);
                var cancel = ButtonOf(no);
                cancel.IsCancel = true;
                cancel.Click += (s, e) => d.DialogResult = false;
                if (no != "")
                    Put(footer, cancel, 1);
                var ok = ButtonOf(yes, "Primary");
                ok.IsDefault = limit == 0;
                Action confirm = () =>
                {
                    if (validate == null || validate())
                        d.DialogResult = true;
                };
                ok.Click += (s, e) => confirm();
                Put(footer, ok, 3);
                panel.Children.Add(footer);
                d.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape)
                    {
                        d.DialogResult = false;
                        e.Handled = true;
                    }
                    else if (limit == 0 && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Enter)
                    {
                        e.Handled = true;
                        confirm();
                    }
                };
                d.Content = new Border
                {
                    Background = Brushes.White,
                    BorderThickness = new Thickness(1),
                    BorderBrush = ColorOf("#E1E4E9"),
                    CornerRadius = new CornerRadius(17),
                    Margin = new Thickness(17),
                    Child = panel,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        BlurRadius = 24,
                        ShadowDepth = 5,
                        Opacity = .15,
                        Color = Colors.Black
                    }
                };
                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                if (limit > 0)
                {
                    seconds.Text = limit + " 秒";
                    timer.Tick += (s, e) =>
                    {
                        seconds.Text = (--limit) + " 秒";
                        if (limit <= 0 && d.IsVisible)
                            d.DialogResult = false;
                    };
                    timer.Start();
                }

                d.ContentRendered += (s, e) =>
                {
                    d.Activate();
                    var target = content.Children.OfType<TextBox>().FirstOrDefault(t => !t.IsReadOnly);
                    if (target != null)
                    {
                        target.Focus();
                        target.CaretIndex = target.Text.Length;
                    }
                    else if (limit > 0)
                        cancel.Focus();
                };
                try
                {
                    return d.ShowDialog() == true;
                }
                finally
                {
                    timer.Stop();
                }
            }
            finally
            {
                dialogOpen = false;
            }
        }

        bool PairPrompt(Peer p, string code)
        {
            var body = new StackPanel();
            body.Children.Add(Paragraph(p.Name + "   ·   " + p.IP));
            var num = Label(code, 34, "#2858CE", true);
            num.HorizontalAlignment = HorizontalAlignment.Center;
            num.FontFamily = new FontFamily("Segoe UI Semibold");
            body.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = ColorOf("#F4F6FA"), Margin = new Thickness(0, 14, 0, 7), Padding = new Thickness(12), Child = num });
            body.Children.Add(Paragraph("请核对两台电脑上的数字。只有两边完全一致，并且你认识这台设备时，才同意配对。"));
            return Dialog("确认设备配对", body, "数字一致，配对", "拒绝", 80);
        }

        bool AcceptPrompt(Transfer t)
        {
            var body = new StackPanel();
            bool known = id.Find(t.Peer.Pin) != null;
            body.Children.Add(Label(t.Peer.Name + "  ·  " + t.Peer.IP, 15, "#244CAA", true, 10));
            body.Children.Add(Paragraph((known ? "已配对" : "未配对，昵称可由对方自行设置，请核对来源") + "  ·  " + t.Peer.Pin.Substring(0, 8), 6));
            var title = Label(t.Data.Title, 16, "#1E2229", true, 15);
            title.TextWrapping = TextWrapping.Wrap;
            title.ToolTip = t.Data.Title;
            body.Children.Add(title);
            body.Children.Add(Paragraph(t.Data.Summary + (t.Data.Kind == "text" ? "  ·  文字仅保存在本次会话中" : "\n保存到 " + id.Pref.Folder)));
            body.Children.Add(Paragraph("仅接收你认识的人发来的内容。接收后不会自动打开文件。"));
            var block = Option("拒绝时同时屏蔽此设备", false);
            if (!known)
                body.Children.Add(block);
            bool yes = Dialog("收到传输请求", body, "接收", "拒绝", 80);
            if (!yes && block.IsChecked == true)
            {
                id.Block(t.Peer.Pin);
                UpdatePeers(true);
            }

            return yes;
        }

        string AskIP()
        {
            var body = new StackPanel();
            var addr = Field("");
            addr.MaxLength = 21;
            body.Children.Add(Paragraph("输入对方窗口左下角的 IPv4 地址。如果后面带有冒号和端口号，请一并输入。"));
            body.Children.Add(addr);
            body.Children.Add(Paragraph("本机 IP   " + (addresses == "" ? "暂不可用" : addresses)));
            return Dialog("通过 IP 连接", body, "连接") ? addr.Text.Trim() : null;
        }

        void Compose()
        {
            if (dialogOpen)
                return;
            var body = new StackPanel();
            var box = Field("", true);
            body.Children.Add(box);
            body.Children.Add(Paragraph("Ctrl + Enter 继续。发送前可核对收件人和文字。"));
            if (!Dialog("写文字", body, "下一步", "取消", 0, () => !String.IsNullOrWhiteSpace(box.Text), 515))
                return;
            try
            {
                Present(Parcel.Message(box.Text));
            }
            catch (Exception e)
            {
                Alert(Explain(e));
            }
        }

        bool Preview(Peer[] targets, Parcel parcel)
        {
            var body = new StackPanel();
            body.Children.Add(Label("发送给 " + targets.Length + " 台设备", 15, "#244EC0", true, 12));
            foreach (var p in targets)
            {
                var who = Paragraph(p.Name + "   ·   " + p.IP + "   ·   " + (id.Find(p.Pin) != null ? "已配对" : "未配对") + "   ·   " + p.Pin.Substring(0, 8), 5);
                who.ToolTip = p.Address + "   ·   " + p.Pin;
                body.Children.Add(who);
            }

            if (targets.Any(x => id.Find(x.Pin) == null))
                body.Children.Add(Paragraph("请核对未配对设备的地址和指纹，勿向陌生人发送隐私内容。"));
            if (parcel.Kind == "text")
            {
                var txt = Field(parcel.Text, true);
                txt.IsReadOnly = true;
                body.Children.Add(txt);
            }
            else if (parcel.Kind == "png")
            {
                body.Children.Add(new Image { Source = ReadImage(parcel.Image, 520), MaxHeight = 205, Stretch = Stretch.Uniform, Margin = new Thickness(0, 12, 0, 0) });
            }
            else
            {
                var roots = parcel.Items.Where(x => !x.Name.Contains("/")).ToArray();
                foreach (var file in roots.Take(5))
                {
                    var row = Columns(40, -1, 70);
                    row.Margin = new Thickness(0, 10, 0, 0);
                    row.Children.Add(Badge(file.Length < 0 ? "\uE8B7" : "\uE8A5", "#F1F3F6", "#394351", 32));
                    var txt = Label(file.Name);
                    txt.ToolTip = file.Name;
                    Put(row, txt, 1);
                    var size = Label(file.Length < 0 ? "文件夹" : Parcel.Format(file.Length), 12, "#727880");
                    size.HorizontalAlignment = HorizontalAlignment.Right;
                    Put(row, size, 2);
                    body.Children.Add(row);
                }

                if (roots.Length > 5)
                    body.Children.Add(Paragraph("另有 " + (roots.Length - 5) + " 项"));
            }

            body.Children.Add(Paragraph(parcel.Summary + "   ·   Ctrl + Enter 发送"));
            return Dialog("确认发送", body, targets.Length == 1 ? "发送" : "群发给 " + targets.Length + " 台", "取消", 0, null, 530);
        }

        CheckBox Option(string title, bool value)
        {
            return new CheckBox
            {
                Content = title,
                IsChecked = value,
                Style = (Style)W.Resources["Switch"],
                Foreground = ColorOf("#282C33"),
                FontSize = 13,
                Margin = new Thickness(0, 12, 0, 0)
            };
        }

        async void Manage()
        {
            if (dialogOpen || busy)
                return;
            var body = new StackPanel();
            body.Children.Add(Paragraph("临时发送直接勾选设备即可。常用设备可配对，核对两台电脑的数字后再确认。"));
            string action = null, pin = null;
            Action<string, string, string> add = (label, cmd, key) =>
            {
                var line = Columns(-1, 103);
                line.Margin = new Thickness(0, 8, 0, 0);
                var title = Label(label, 13);
                title.ToolTip = label + "  ·  " + key;
                line.Children.Add(title);
                var btn = ButtonOf(cmd);
                btn.Height = 33;
                Put(line, btn, 1);
                btn.Click += (s, e) =>
                {
                    action = cmd;
                    pin = key;
                    Window.GetWindow(btn).DialogResult = true;
                };
                body.Children.Add(line);
            };
            foreach (var p in peers.Values.Where(x => id.Find(x.Pin) == null).OrderBy(x => x.Name))
                add(p.Name + "  ·  " + p.IP, "配对", p.Pin);
            foreach (var c in id.All())
                add(c.Name + "  ·  " + c.Pin.Substring(0, 8), "解除配对", c.Pin);
            foreach (var blocked in id.Pref.Blocked)
                add("已屏蔽  ·  " + blocked.Substring(0, 8), "取消屏蔽", blocked);
            if (body.Children.Count == 1)
                body.Children.Add(Paragraph("暂无可管理的设备。请确认双方都已选择「附近可见」。"));
            body.Children.Add(Paragraph("在「设置」中可为每台已配对设备单独开启文件自动接收。"));
            if (!Dialog("配对与管理", body, "完成", "", 0, null, 500) || action == null)
                return;
            if (action == "取消屏蔽")
            {
                id.Unblock(pin);
                id.Save();
                Alert("已取消屏蔽。");
                return;
            }

            if (action == "解除配对")
            {
                if (MessageBox.Show(W, "解除后将停止自动接收这台设备的文件。确定解除配对？", "纸鸢快传", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                id.Forget(pin);
                recipients.Remove(pin);
                UpdatePeers(true);
                Alert("已解除配对。");
                return;
            }

            Peer peer;
            if (!peers.TryGetValue(pin, out peer))
            {
                Alert("对方已离线。");
                return;
            }

            busy = true;
            try
            {
                Alert("请对方打开主窗口，一起核对配对码。");
                var found = await Task.Run(() => net.Pair(peer));
                Found(found);
                Alert("已与 " + found.Name + " 配对。");
            }
            catch (Exception ex)
            {
                Alert(Explain(ex));
            }
            finally
            {
                busy = false;
            }
        }

        void UpdateMode()
        {
            string mode = id.Pref.Mode;
            bool hidden = !id.Pref.Welcomed || mode == "hidden", restricted = mode == "trusted";
            T("ModeLabel").Text = hidden ? "暂停收发" : restricted ? "仅已配对" : "附近可见";
            El<System.Windows.Shapes.Ellipse>("ModeDot").Fill = ColorOf(hidden ? "#A2ADBD" : restricted ? "#4F73DD" : "#13B285");
            T("SearchTip").Text = hidden ? "在右上方更改接收范围" : restricted ? "已隐藏广播。使用下方 IP 连接\n或请对方开启「附近可见」" : "在其他电脑上打开纸鸢快传\n连接到同一个局域网";
            B("AddIP").IsEnabled = !hidden;
            B("Refresh").IsEnabled = !hidden;
        }

        void VisibilitySettings()
        {
            if (dialogOpen)
                return;
            var body = new StackPanel();
            var nearby = new RadioButton
            {
                Content = "附近可见",
                IsChecked = id.Pref.Mode == "nearby",
                Margin = new Thickness(0, 16, 0, 0)
            };
            var trusted = new RadioButton
            {
                Content = "仅已配对",
                IsChecked = id.Pref.Mode == "trusted",
                Margin = new Thickness(0, 16, 0, 0)
            };
            var hidden = new RadioButton
            {
                Content = "暂停收发",
                IsChecked = id.Pref.Mode == "hidden",
                Margin = new Thickness(0, 16, 0, 0)
            };
            body.Children.Add(nearby);
            body.Children.Add(Paragraph("广播昵称和设备指纹。未配对设备每次发送都需要你确认。", 4));
            body.Children.Add(trusted);
            body.Children.Add(Paragraph("停止广播，只允许已配对的设备连接。双方都开启时，可通过 IP 连接。", 4));
            body.Children.Add(hidden);
            body.Children.Add(Paragraph("暂停发现和新请求，进行中的传输会继续。", 4));
            if (!Dialog("接收范围", body, "保存"))
                return;
            id.Pref.Mode = hidden.IsChecked == true ? "hidden" : trusted.IsChecked == true ? "trusted" : "nearby";
            id.Save();
            UpdateMode();
            NetInfo();
            UpdatePeers(true);
            net.Announce();
        }

        void Settings()
        {
            EditSettings();
        }
    }
}
