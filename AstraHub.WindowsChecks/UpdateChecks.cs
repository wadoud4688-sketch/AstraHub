using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AstraHub.Services;

/// <summary>
/// Fausses mises à jour, servies par un faux GitHub sur cet ordinateur : ce que pourrait publier quelqu'un qui a volé le compte.
/// Aucune ne doit être proposée ni rester sur le disque ; la vraie, elle, passe. Rien n'est jamais lancé.
/// </summary>
internal static class UpdateChecks
{
    private const string Version = "9999.01";
    private static byte[] _setup = [], _served = [];
    private static string? _signature, _digest;
    private static long _size;

    public static void Verify() => Task.Run(RunAsync).GetAwaiter().GetResult();

    private static async Task RunAsync()
    {
        using var author = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var thief = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = author.ExportParameters(false).Q;
        var keys = new UpdateSignature.Key[] { new("essai", Base64Url.EncodeToString(q.X), Base64Url.EncodeToString(q.Y)) };
        byte[] genuine = RandomNumberGenerator.GetBytes(300_000), fake = RandomNumberGenerator.GetBytes(300_000);

        using var stop = new CancellationTokenSource();
        var (listener, root) = Listen();
        var server = ServeAsync(listener, root);
        string before = UpdateService.ApiBase, file = Path.Combine(UpdateService.DownloadDir, $"AstraHub-Setup-{Version}.exe");
        UpdateService.ApiBase = root.TrimEnd('/');
        try
        {
            // Refusées dès la recherche : ni fenêtre, ni téléchargement.
            await Refused("sans signature", fake, null);
            await Refused("signature illisible", fake, "Not Found");
            await Refused("signature énorme", fake, new string('x', 3_000_000));
            await Refused("signée par une autre clé", fake, Sign(thief, Version, fake));
            await Refused("vraie signature, autre fichier de taille différente", fake[..200_000], Sign(author, Version, genuine));
            await Refused("vraie signature, autre fichier de même taille", fake, Sign(author, Version, genuine));
            await Refused("ancienne version bien signée, remise sous un numéro plus haut", genuine, Sign(author, "2.32.2", genuine));
            await Refused("signature d'une réparation d'AstraBlocker", fake, Sign(author, Version, fake, "AstraBlocker/reparations/1"));
            Publish(fake, Sign(thief, Version, fake));
            if (await new UpdateService().CheckAsync(true) != null) throw new InvalidOperationException("Mise à jour : la clé d'un voleur a été acceptée par AstraHub.");

            // Refusées au téléchargement : GitHub n'annonce pas d'empreinte, ou le fichier est changé après la recherche.
            await RefusedAtDownload("autre fichier de même taille", fake);
            await RefusedAtDownload("un seul octet changé", [.. genuine[..^1], (byte)(genuine[^1] ^ 1)]);
            await RefusedAtDownload("fichier rallongé", [.. genuine, 0]);
            await RefusedAtDownload("fichier coupé", genuine[..^1]);
            await RefusedAtDownload("fichier vide", []);
            var unsigned = new UpdateInfo(new Version(9999, 1, 0), Version, "", root + "setup", genuine.Length, null, "");
            Publish(genuine, null);
            if (await new UpdateService(keys).DownloadAsync(unsigned, null, stop.Token) != null || File.Exists(file)) throw new InvalidOperationException("Mise à jour : version jamais vérifiée téléchargée.");

            // La vraie, avec et sans l'empreinte de GitHub.
            foreach (bool digest in new[] { true, false })
            {
                Publish(genuine, Sign(author, Version, genuine), digest);
                var updates = new UpdateService(keys);
                int announced = 0;
                updates.Found += _ => announced++;
                var info = await updates.CheckAsync(true) ?? throw new InvalidOperationException("Mise à jour signée refusée : " + updates.Status);
                string? setup = await updates.DownloadAsync(info, null, stop.Token);
                if (announced != 1 || setup != file || !File.ReadAllBytes(file).AsSpan().SequenceEqual(genuine)) throw new InvalidOperationException("Mise à jour signée mal reçue : " + updates.Status);
                File.Delete(file);
            }
            Console.WriteLine("Mises à jour signées : 15 fausses refusées, la vraie acceptée.");
        }
        finally
        {
            UpdateService.ApiBase = before;
            listener.Close();
            await server;
            if (File.Exists(file)) File.Delete(file);
        }

        async Task Refused(string what, byte[] setup, string? signature)
        {
            Publish(setup, signature);
            var updates = new UpdateService(keys);
            bool announced = false;
            updates.Found += _ => announced = true;
            if (await updates.CheckAsync(true) != null || updates.Available != null || announced) throw new InvalidOperationException($"Fausse mise à jour proposée ({what}).");
            if (!updates.Status.Contains("sans signature valable")) throw new InvalidOperationException($"Fausse mise à jour mal expliquée ({what}) : {updates.Status}");
        }

        async Task RefusedAtDownload(string what, byte[] served)
        {
            Publish(genuine, Sign(author, Version, genuine), digest: false);
            var updates = new UpdateService(keys);
            var info = await updates.CheckAsync(true) ?? throw new InvalidOperationException("Mise à jour signée refusée : " + updates.Status);
            _served = served;
            if (await updates.DownloadAsync(info, null, stop.Token) != null || File.Exists(file) || File.Exists(file + ".part"))
                throw new InvalidOperationException($"Faux setup accepté ou laissé sur le disque ({what}).");
        }
    }

    private static void Publish(byte[] setup, string? signature, bool digest = true)
    {
        _setup = _served = setup;
        _signature = signature;
        _size = setup.Length;
        _digest = digest ? "sha256:" + Hash(setup) : null;
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string Sign(ECDsa key, string version, byte[] setup, string? purpose = null)
    {
        byte[] text = UpdateSignature.Message(version, setup.Length, Hash(setup));
        if (purpose != null) text = Encoding.UTF8.GetBytes(purpose + Encoding.UTF8.GetString(text)["AstraHub/maj/1".Length..]);
        string sig = Base64Url.EncodeToString(key.SignData(text, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        return JsonSerializer.Serialize(new { v = 1, version, taille = setup.Length, sha256 = Hash(setup), sig });
    }

    private static (HttpListener, string) Listen()
    {
        for (int attempt = 0; ; attempt++)
        {
            string root = $"http://localhost:{Random.Shared.Next(20_000, 60_000)}/";
            var listener = new HttpListener { Prefixes = { root } };
            try { listener.Start(); return (listener, root); }
            catch (HttpListenerException) when (attempt < 20) { listener.Close(); }
        }
    }

    private static async Task ServeAsync(HttpListener listener, string root)
    {
        while (true)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            try
            {
                byte[] body = context.Request.Url!.AbsolutePath switch
                {
                    "/setup" => _served,
                    "/setup.sig" => Encoding.UTF8.GetBytes(_signature ?? ""),
                    _ => Release(root),
                };
                context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }   // AstraHub a coupé : fichier trop grand
        }
    }

    private static byte[] Release(string root)
    {
        string name = $"AstraHub-Setup-{Version}.exe";
        var assets = new List<object> { new { name, browser_download_url = root + "setup", size = _size, digest = _digest } };
        if (_signature != null) assets.Add(new { name = name + UpdateSignature.Suffix, browser_download_url = root + "setup.sig", size = _signature.Length, digest = (string?)null });
        return JsonSerializer.SerializeToUtf8Bytes(new { tag_name = "v" + Version, assets });
    }
}
