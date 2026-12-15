using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Serialization;
using System.Text.RegularExpressions;

namespace LanKite
{
    public class Known
    {
        public string Pin, Name;
        public bool DirectFiles;
    }

    public class Preferences
    {
        public string Name = "纸鸢 " + Guid.NewGuid().ToString("N").Substring(0, 4).ToUpperInvariant();
        public string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "纸鸢快传");
        public bool Welcomed;
        public string Mode = "nearby";
        public List<string> Blocked = new List<string>();
        public List<Known> Contacts = new List<Known>();
    }

    public sealed class Identity
    {
        public readonly string Root, Pin;
        public readonly X509Certificate2 Cert;
        public readonly Preferences Pref;
        readonly object gate = new object ();
        public Identity(string root)
        {
            Root = root;
            Directory.CreateDirectory(root);
            var f = Path.Combine(root, "settings.xml");
            if (File.Exists(f))
                using (var stream = File.OpenRead(f))
                    Pref = (Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(stream);
            else
                Pref = new Preferences();
            f = Path.Combine(root, "device.bin");
            if (!File.Exists(f))
            {
                using (var rsa = new RSACng(2048))
                {
                    var req = new CertificateRequest("CN=LanKite-" + Guid.NewGuid().ToString("N"), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    using (var c = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-2), DateTimeOffset.Now.AddYears(10)))
                    {
                        var raw = c.Export(X509ContentType.Pfx, "");
                        using (var dest = new FileStream(f, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            var secure = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
                            dest.Write(secure, 0, secure.Length);
                        }

                        Array.Clear(raw, 0, raw.Length);
                    }
                }
            }

            var data = ProtectedData.Unprotect(File.ReadAllBytes(f), null, DataProtectionScope.CurrentUser);
            Cert = new X509Certificate2(data, "", X509KeyStorageFlags.UserKeySet);
            Array.Clear(data, 0, data.Length);
            Pin = Fingerprint(Cert);
        }

        public static string Fingerprint(X509Certificate cert)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData())).Replace("-", "");
        }

        public void Save()
        {
            lock (gate)
            {
                var file = Path.Combine(Root, "settings.xml");
                using (var dest = File.Create(file + ".tmp"))
                    new XmlSerializer(typeof(Preferences)).Serialize(dest, Pref);
                if (File.Exists(file))
                    File.Replace(file + ".tmp", file, null);
                else
                    File.Move(file + ".tmp", file);
            }
        }

        public Known Find(string pin)
        {
            lock (gate)
                return Pref.Contacts.FirstOrDefault(x => x.Pin == pin);
        }

        public bool Blocked(string pin)
        {
            lock (gate)
                return Pref.Blocked.Contains(pin);
        }

        public void Block(string pin)
        {
            lock (gate)
            {
                Pref.Contacts.RemoveAll(x => x.Pin == pin);
                if (!Blocked(pin))
                    Pref.Blocked.Add(pin);
                Save();
            }
        }

        public void Unblock(string pin)
        {
            lock (gate)
                Pref.Blocked.Remove(pin);
        }

        public bool CanContact(string pin)
        {
            lock (gate)
                return Pref.Welcomed && !Blocked(pin) && (Pref.Mode == "nearby" || Pref.Mode == "trusted" && Find(pin) != null);
        }

        public bool DirectFilesWith(string pin)
        {
            lock (gate)
            {
                var p = Find(pin);
                return p != null && p.DirectFiles;
            }
        }

        public void SetDirectFiles(string pin, bool enabled)
        {
            lock (gate)
            {
                var p = Find(pin);
                if (p != null)
                    p.DirectFiles = enabled;
            }
        }

        public void Trust(Peer p)
        {
            lock (gate)
            {
                if (!CanContact(p.Pin))
                    throw new IOException("当前不可添加此设备。");
                bool direct = DirectFilesWith(p.Pin);
                Pref.Contacts.RemoveAll(x => x.Pin == p.Pin);
                Pref.Contacts.Add(new Known { Pin = p.Pin, Name = p.Name, DirectFiles = direct });
                Save();
            }
        }

        public void Forget(string pin)
        {
            lock (gate)
            {
                Pref.Contacts.RemoveAll(x => x.Pin == pin);
                Save();
            }
        }

        public Known[] All()
        {
            lock (gate)
                return Pref.Contacts.ToArray();
        }

        public static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]", "").Trim();
            if (s.Length == 0)
                return "Windows 电脑";
            int n = Math.Min(32, s.Length);
            return s.Substring(0, Char.IsHighSurrogate(s[n - 1]) ? n - 1 : n);
        }
    }

    public sealed class Peer
    {
        public string Pin, IP, Name;
        public DateTime Seen = DateTime.UtcNow;
        public const int DefaultPort = 48761;
        public int Port = DefaultPort;
        public string Address
        {
            get
            {
                return Port > 0 && Port != DefaultPort ? IP + ":" + Port : IP;
            }
        }
    }

    public class Item
    {
        public string Source, Name;
        public long Length; // -1 = directory
    }

    public class Parcel
    {
        public const int MaxText = 4 * 1024 * 1024, MaxImage = 64 * 1024 * 1024, MaxCount = 20000;
        public string Kind, Title, Text, Location;
        public byte[] Image;
        public int Count;
        public long Size;
        public List<Item> Items = new List<Item>();
        // Each transfer owns its list and retry state, while the read-only payload is shared.
        public Parcel ForRecipient()
        {
            var copy = (Parcel)MemberwiseClone();
            copy.Items = new List<Item>(Items);
            return copy;
        }

        public static Parcel Message(string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new IOException("请输入要发送的文字。");
            var n = Encoding.UTF8.GetByteCount(text);
            if (n > MaxText)
                throw new IOException("文字超过 4 MB，请保存为文件后发送。");
            return new Parcel
            {
                Kind = "text",
                Title = "文字消息",
                Size = n,
                Count = 1,
                Text = text
            };
        }

        public static Parcel Picture(byte[] data)
        {
            if (data.Length > MaxImage)
                throw new IOException("截图超过 64 MB，请保存为文件后发送。");
            return new Parcel
            {
                Kind = "png",
                Title = "剪贴板截图",
                Size = data.Length,
                Count = 1,
                Image = data
            };
        }

        public static Parcel Files(string[] paths)
        {
            var p = new Parcel
            {
                Kind = "files"
            };
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var full = Path.GetFullPath(path).TrimEnd('\\');
                var name = Path.GetFileName(full);
                if (!roots.Add(name))
                    throw new IOException("所选内容包含同名项目，请分批发送。");
                p.Add(full, name, 0);
            }

            if (p.Count == 0)
                throw new IOException("请先选择文件。");
            p.Title = FileTitle(p.Items[0].Name, p.Items[0].Length < 0, roots.Count);
            return p;
        }

        public static string FileTitle(string first, bool directory, int count)
        {
            return first + (count > 1 ? " 等 " + count + " 项" : directory ? "（文件夹）" : "");
        }

        void Add(string path, string name, int depth)
        {
            ValidatePath(name);
            if (++Count > MaxCount || depth > 64)
                throw new IOException("单次最多传输 20000 个项目，文件夹最多 64 层。请分批发送。");
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new IOException("请先将云文件下载到本地，并移除符号链接或目录联接。\n" + name);
            bool dir = (attrs & FileAttributes.Directory) != 0;
            long len = dir ? -1 : new FileInfo(path).Length;
            Items.Add(new Item { Source = path, Name = name, Length = len });
            if (dir)
                foreach (var child in Directory.EnumerateFileSystemEntries(path))
                    Add(child, name + "/" + Path.GetFileName(child), depth + 1);
            else
                checked
                {
                    Size += len;
                }
        }

        public static void ValidatePath(string relative)
        {
            if (String.IsNullOrEmpty(relative) || relative.Length > 2048 || relative.Contains("\\") || relative.Length - relative.Replace("/", "").Length > 64)
                throw new IOException("文件路径无效。");
            foreach (var part in relative.Split('/'))
            {
                if (part.Length < 1 || part.Length > 255 || part != part.Trim() || part.EndsWith(".") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(part, @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)|[\u202a-\u202e\u2066-\u2069]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    throw new IOException("文件名不适用于 Windows，请重命名后重试。");
            }
        }

        public static string Format(long size)
        {
            double v = size;
            string[] units =
            {
                "B",
                "KB",
                "MB",
                "GB",
                "TB",
                "PB"
            };
            int i = 0;
            while (v >= 1024 && i < 5)
            {
                i++;
                v /= 1024;
            }

            return v.ToString("0.#") + " " + units[i];
        }

        public string Summary
        {
            get
            {
                return (Kind == "files" && Count > 1 ? Count + " 个项目  ·  " : "") + Format(Size);
            }
        }

        public void Check()
        {
            if (Count < 1 || Size < 0 || Count > MaxCount || Size > 1L << 50 || (Kind != "text" && Kind != "png" && Kind != "files") || (Kind != "files" && (Count != 1 || Size == 0 || Size > (Kind == "text" ? MaxText : MaxImage))))
                throw new IOException("不支持的传输内容或大小。");
        }
    }
}
