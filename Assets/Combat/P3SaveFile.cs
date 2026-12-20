using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace FleetSurvival.Combat
{
    internal static class P3SaveFile
    {
        [DataContract]
        private sealed class Envelope
        {
            [DataMember] public string Format;
            [DataMember] public int Schema;
            [DataMember] public string Payload;
            [DataMember] public string Digest;
        }

        private static readonly object Gate = new();

        internal static byte[] Encode<T>(T value)
        {
            using var stream = new MemoryStream();
            new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
            return stream.ToArray();
        }

        internal static T Decode<T>(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, false);
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }

        private static string Digest(string format, string payload)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(format + "\n1\n" + payload)));
        }

        private static byte[] Unpack(byte[] bytes, string format, bool legacy)
        {
            var envelope = Decode<Envelope>(bytes) ?? throw new SerializationException("Empty save");
            if (legacy && envelope.Format == null && envelope.Payload == null && envelope.Digest == null &&
                envelope.Schema == 0) return bytes;
            if (envelope.Schema > 1 || (envelope.Format != null && envelope.Format != format))
                throw new NotSupportedException("Unsupported save format or version");
            if (envelope.Schema != 1 || envelope.Format != format || envelope.Payload == null ||
                envelope.Digest != Digest(format, envelope.Payload))
                throw new SerializationException("Invalid save checksum");
            return Encoding.UTF8.GetBytes(envelope.Payload);
        }

        internal static T Read<T>(string path, string format, Func<byte[], T> parse, bool legacy = false)
            where T : class
        {
            lock (Gate)
            {
                Exception failure = null;
                foreach (string file in new[] { path + ".commit", path, path + ".bak" })
                {
                    try
                    {
                        return parse(Unpack(File.ReadAllBytes(file), format, legacy));
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                    catch (Exception ex) when (ex is SerializationException or System.Xml.XmlException or FormatException)
                    {
                        failure = ex;
                    }
                }
                if (failure != null) throw new SerializationException("No valid save or backup", failure);
                return null;
            }
        }

        // A published commit is authoritative until both independently readable copies exist.
        internal static Task Write(string path, string format, byte[] snapshot, Action<int> checkpoint = null,
            Action beforePublish = null)
        {
            return Task.Run(() =>
            {
                string payload = Encoding.UTF8.GetString(snapshot);
                var bytes = Encode(new Envelope { Format = format, Schema = 1, Payload = payload,
                    Digest = Digest(format, payload) });
                lock (Gate)
                {
                    using var writer = new FileStream(path + ".lock", FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                    beforePublish?.Invoke();
                    if (File.Exists(path + ".commit"))
                    {
                        var previous = File.ReadAllBytes(path + ".commit");
                        try { Unpack(previous, format, false); }
                        catch (Exception ex) when (ex is SerializationException or System.Xml.XmlException or FormatException)
                        {
                            previous = null;
                        }
                        if (previous != null)
                        {
                            Publish(path, previous);
                            Publish(path + ".bak", previous);
                            File.Delete(path + ".commit");
                        }
                    }
                    checkpoint?.Invoke(0);
                    Publish(path + ".commit", bytes);
                    checkpoint?.Invoke(1);
                    Publish(path, bytes);
                    checkpoint?.Invoke(2);
                    Publish(path + ".bak", bytes);
                    checkpoint?.Invoke(3);
                    File.Delete(path + ".commit");
                }
            });
        }

        private static void Publish(string target, byte[] bytes)
        {
            string temp = target + ".tmp";
            try
            {
                using (var stream = File.Create(temp))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
            }
            finally { File.Delete(temp); }
        }
    }
}
