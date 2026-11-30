using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Bloodmoon
{
    // Обновление: новый exe ставится, только если совпали SHA-256 и подпись ECDSA P-256 над всем файлом.
    static class Updater
    {
        const string PublicKey = "d741L+9j+I7JkPneifbcjKbFC3NNrWqhFxbW3BVEF+ezRwoOBkB+nbj50LGRr/rgvRGj7i4nofAhbzaKcfkNTA==";
        static readonly string[] Feeds =
        {
            "https://direct.190x4.pw/updates/bloodmoon/latest.json",
            "https://github.com/pathetixx/190x4-steam-theme/releases/download/bloodmoon-latest/latest.json"
        };

        // Для проверки на тестовой сборке. Подпись обязательна и здесь.
        public static readonly string TestFeed = Environment.GetEnvironmentVariable("BLOODMOON_TEST_FEED");

        // progress задан, когда проверку запустили из окна: новая версия откроет окно снова.
        public static async Task<string> Check(Action<int> progress)
        {
            // Ask every feed at once: a stale mirror must not hide a newer release on GitHub.
            var feeds = TestFeed != null ? new[] { TestFeed } : Feeds;
            var found = (await Task.WhenAll(feeds.Select(f => Read(f))).ConfigureAwait(false)).Where(m => m != null).ToList();
            if (found.Count == 0) return "Не удалось проверить обновления";
            // Newest first; OrderByDescending is stable, so on a tie the earlier feed (the mirror) wins.
            var updates = found.Where(m => m.Version > Paths.CurrentVersion).OrderByDescending(m => m.Version).ToList();
            if (updates.Count == 0) return "Установлена последняя версия";
            foreach (var m in updates)
            {
                try
                {
                    // Apply ends the process once the new exe is verified and started.
                    await Apply(m.Url, m.Sha256, m.Signature, progress).ConfigureAwait(false);
                    return "Обновляю до " + m.Version;
                }
                catch (Exception e) { Paths.Log("update " + m.Url + ": " + e.Message); }
            }
            return "Не удалось скачать обновление";
        }

        sealed class Manifest
        {
            public Version Version;
            public string Url, Sha256, Signature;
        }

        static async Task<Manifest> Read(string feed)
        {
            try
            {
                using (var w = new Downloader())
                {
                    var download = w.DownloadStringTaskAsync(feed);
                    // HttpWebRequest ignores Timeout for async calls, so a hung feed is capped here.
                    if (await Task.WhenAny(download, Task.Delay(TimeSpan.FromSeconds(20))).ConfigureAwait(false) != download)
                    {
                        w.CancelAsync();
                        throw new TimeoutException("нет ответа за 20 с");
                    }
                    var m = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(await download.ConfigureAwait(false));
                    return new Manifest
                    {
                        Version = new Version((string)m["version"]),
                        Url = (string)m["url"],
                        Sha256 = (string)m["sha256"],
                        Signature = (string)m["signature"]
                    };
                }
            }
            catch (Exception e) { Paths.Log("update " + feed + ": " + e.Message); return null; }
        }

        static async Task Apply(string url, string sha256, string signature, Action<int> progress)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "190x4-Bloodmoon-update.exe");
            using (var w = new Downloader())
            {
                if (progress != null) w.DownloadProgressChanged += (s, e) => progress(e.ProgressPercentage);
                await w.DownloadFileTaskAsync(url, tmp).ConfigureAwait(false);
            }
            var data = File.ReadAllBytes(tmp);
            if (!Verify(data, sha256, signature))
            {
                File.Delete(tmp);
                throw new InvalidDataException("подпись обновления не совпала");
            }
            Paths.Log("update verified");
            Process.Start(new ProcessStartInfo(tmp, progress != null ? "--apply-update --reopen" : "--apply-update") { UseShellExecute = false });
            Environment.Exit(0);
        }

        public static bool Verify(byte[] data, string sha256, string signature)
        {
            using (var sha = SHA256.Create())
            {
                var hex = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                if (!string.Equals(hex, sha256, StringComparison.OrdinalIgnoreCase)) return false;
            }
            // BCRYPT_ECDSA_PUBLIC_P256_MAGIC + длина координаты + X и Y
            var blob = new byte[] { 0x45, 0x43, 0x53, 0x31, 32, 0, 0, 0 }.Concat(Convert.FromBase64String(PublicKey)).ToArray();
            using (var key = CngKey.Import(blob, CngKeyBlobFormat.EccPublicBlob))
            using (var ec = new ECDsaCng(key) { HashAlgorithm = CngAlgorithm.Sha256 })
                return ec.VerifyData(data, Convert.FromBase64String(signature));
        }
    }
}
