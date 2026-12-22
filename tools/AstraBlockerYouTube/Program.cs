// Contrôle d'AstraBlocker sur YouTube avant chaque version.
// Lance un Chrome sans fenêtre avec un profil temporaire neuf (jamais celui de l'utilisateur, aucun compte connecté),
// y charge l'extension non empaquetée, puis ouvre chaque vidéo et vérifie qu'elle joue vraiment : le temps avance, une
// image est décodée, aucune pub ne passe à la fin, aucune erreur du lecteur, et page.js est bien chargé. Enfin, une
// page de recherche doit afficher ses résultats sans pub visible.
// Le profil est supprimé à la fin. Code de sortie : nombre de contrôles en échec.
//
// Usage : dotnet run --project tools/AstraBlockerYouTube -- [--extension <dossier>] [--sans-extension]
//         [--chrome <chrome.exe>] [--secondes 24] [id de vidéo ...]
// Par défaut : l'extension d'AstraHub/Assets/astrablocker et cinq vidéos publiques.
// Un profil déconnecté ne reproduit pas toutes les réponses du serveur.
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

string? extension = null, chrome = null;
bool sansExtension = false;
int secondes = 24;
var videos = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--carte":
        case "--panneau": break;
        case "--etendu": videos.AddRange(new[] { "shorts/SUoZGi3LMIE", "@FRANCE24/live", "LXb3EKWsInQ", "dQw4w9WgXcQ&list=RDdQw4w9WgXcQ" }); break;
        case "--extension": extension = args[++i]; break;
        case "--sans-extension": sansExtension = true; break;
        case "--chrome": chrome = args[++i]; break;
        case "--secondes": secondes = int.Parse(args[++i]); break;
        default: videos.Add(args[i]); break;
    }
}
if (videos.Count == 0) videos.AddRange(new[] { "kJQP7kiw5Fk", "9bZkp7q19f0", "dQw4w9WgXcQ", "RgKAFK5djSk", "jNQXAC9IVRw" });
chrome ??= new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe" }.FirstOrDefault(File.Exists);
if (chrome == null) { Console.Error.WriteLine("Chrome introuvable : --chrome <chemin de chrome.exe>."); return 100; }
if (!sansExtension)
{
    extension ??= FindExtension();
    if (extension == null || !File.Exists(Path.Combine(extension, "manifest.json"))) { Console.Error.WriteLine("Extension introuvable : --extension <dossier>."); return 100; }
    extension = Path.GetFullPath(extension);
}

string profil = Directory.CreateTempSubdirectory("astrablocker-controle-").FullName;
// Chrome écrit dans le dossier d'une extension non empaquetée (_metadata) : il charge une copie, jamais l'original.
if (extension != null)
{
    string copie = Path.Combine(profil, "extension");
    foreach (var f in Directory.EnumerateFiles(extension, "*", SearchOption.AllDirectories))
    {
        if (Path.GetRelativePath(extension, f).StartsWith("_metadata")) continue;
        string cible = Path.Combine(copie, Path.GetRelativePath(extension, f));
        Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
        File.Copy(f, cible);
    }
    extension = copie;
}
var toChrome = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
var fromChrome = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
var psi = new ProcessStartInfo(chrome) { UseShellExecute = false };
foreach (var a in new[] { "--headless=new", $"--user-data-dir={profil}", "--no-first-run", "--no-default-browser-check", "--mute-audio",
             "--autoplay-policy=no-user-gesture-required", "--window-size=1280,800", "--remote-debugging-pipe",
             $"--remote-debugging-io-pipes={toChrome.GetClientHandleAsString()},{fromChrome.GetClientHandleAsString()}",
             "--enable-unsafe-extension-debugging", "about:blank" })
    psi.ArgumentList.Add(a);
using var process = Process.Start(psi)!;
toChrome.DisposeLocalCopyOfClientHandle();
fromChrome.DisposeLocalCopyOfClientHandle();

int nextId = 0;
var waiting = new System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource<JsonNode>>();
_ = Task.Run(() =>
{
    var buffer = new MemoryStream();
    int b;
    while ((b = fromChrome.ReadByte()) >= 0)
    {
        if (b != 0) { buffer.WriteByte((byte)b); continue; }
        var message = JsonNode.Parse(Encoding.UTF8.GetString(buffer.ToArray()));
        buffer.SetLength(0);
        if (message?["id"] is JsonNode id && waiting.TryRemove((int)id, out var done)) done.TrySetResult(message);
    }
    foreach (var w in waiting.Values) w.TrySetException(new IOException("Chrome s'est fermé."));
});
async Task<JsonNode> Send(string method, object? parameters = null, string? session = null)
{
    int id = Interlocked.Increment(ref nextId);
    var done = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
    waiting[id] = done;
    var message = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = JsonSerializer.SerializeToNode(parameters ?? new { }) };
    if (session != null) message["sessionId"] = session;
    lock (toChrome) { toChrome.Write(Encoding.UTF8.GetBytes(message.ToJsonString() + "\0")); toChrome.Flush(); }
    var reply = await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
    if (reply["error"] is JsonNode error) throw new InvalidOperationException($"{method} : {error["message"]}");
    return reply["result"]!;
}

int echecs = 0;
string? extensionId = null;
try
{
    if (extension != null)
    {
        var loaded = await Send("Extensions.loadUnpacked", new { path = extension });
        extensionId = loaded["id"]?.ToString();
        Console.WriteLine($"Extension chargée ({loaded["id"]}), version {JsonNode.Parse(File.ReadAllText(Path.Combine(extension, "manifest.json")))?["version"]}");
        await Task.Delay(1500); // le service de fond enregistre les scripts de page
    }
    else Console.WriteLine("Sans extension (référence).");
    if (extension != null && args.Contains("--carte"))
    {
        // Document local vierge, sans annonceur ni appel réseau. Contrôler le coût hors pub et le passage de la carte.
        var target = await Send("Target.createTarget", new { url = "about:blank" });
        string targetId = target["targetId"]!.ToString();
        string session = (await Send("Target.attachToTarget", new { targetId, flatten = true }))["sessionId"]!.ToString();
        var script = File.ReadAllText(Path.Combine(extension, "reglages-youtube.js")) + "\n" +
            File.ReadAllText(Path.Combine(extension, "page.js")) + "\n" + """
            (async () => {
              document.body.innerHTML = '<div id="movie_player"><video></video><div class="video-ads"></div></div>';
              const p = document.querySelector('#movie_player'), v = p.querySelector('video'), box = p.lastChild;
              let erreurs = 0, clics = 0;
              const tour = () => new Promise(resolve => setTimeout(resolve, 320));
              let scans = 0;
              v.style.opacity = '0.85';
              v.style.visibility = 'visible';
              const selection = p.querySelectorAll.bind(p);
              p.querySelectorAll = s => { if (s.includes('skip')) scans++; return selection(s); };
              for (let i=0; i<100; i++) p.classList.toggle('lecture');
              await tour();
              if (scans) throw Error('recherche de bouton pendant la lecture');
              if (v.style.opacity !== '0.85' || v.style.getPropertyPriority('visibility')) throw Error('style forcé');
              v.dispatchEvent(new Event('play'));
              p.classList.add('ad-showing');
              await tour();
              if (!v.muted) throw Error('son non coupé');
              v.remove();
              box.innerHTML = '<button hidden class="ytp-skip-ad-button">Ignorer</button><button>Inscription</button><button disabled>Ignorer</button>';
              const skip = box.lastChild;
              box.onclick = e => { if (e.target === skip) clics++; else erreurs++; };
              await tour();
              if (clics || erreurs) throw Error('clic prématuré');
              const t = performance.now();
              skip.disabled = false;
              while (!clics && performance.now() - t < 800) await new Promise(resolve => setTimeout(resolve, 5));
              const delai = performance.now() - t;
              p.classList.remove('ad-showing');
              box.replaceChildren();
              await tour();
              if (v.muted || erreurs || clics !== 1 || delai >= 800) throw Error('carte ou restauration audio');
              return 'Aucune recherche hors pub. Carte simulée sans vidéo, un clic en ' + delai.toFixed(1) + ' ms, son restauré';
            })()
            """;
        var check = await Send("Runtime.evaluate", new { expression = script, awaitPromise = true, returnByValue = true }, session);
        if (check["exceptionDetails"] != null) { echecs++; Console.WriteLine(check["result"]?["description"]); }
        else Console.WriteLine(check["result"]?["value"]);
        await Send("Target.closeTarget", new { targetId });
    }
    const string sonde = """
        (() => {
          const short = location.pathname.startsWith('/shorts/');
          const active = short && [...document.querySelectorAll('video')].find(v => !v.paused && v.videoWidth);
          const mp = active?.closest?.('.html5-video-player') || document.querySelector('ytd-reel-video-renderer[is-active] .html5-video-player') || document.querySelector('#movie_player');
          const v = active || mp?.querySelector('video');
          let sante = null; try { sante = JSON.parse(sessionStorage.getItem('astraYtSante2') || sessionStorage.getItem('astraYtSante1') || 'null'); } catch (_) {}
          const q = v?.getVideoPlaybackQuality?.();
          return JSON.stringify({ live: !!(mp?.getVideoData?.()?.isLive || mp?.getPlayerResponse?.()?.videoDetails?.isLive), playlist: !!document.querySelector('ytd-playlist-panel-renderer #items a'),
            shorts: location.pathname.startsWith('/shorts/'), quality: mp?.getPlaybackQuality?.(),
            ready: v?.readyState, h: v?.videoHeight, status: mp?.getPlayerResponse?.()?.playabilityStatus?.status,
            reason: mp?.getPlayerResponse?.()?.playabilityStatus?.reason, title: document.title,
            videos: [...document.querySelectorAll('video')].map(x => [x.paused,x.readyState,x.videoWidth]),
            startup: performance.getEntriesByName('first-contentful-paint')[0]?.startTime, playing: window.__firstPlaying,
            ext: !!window.__astrahubYt, pub: mp ? mp.classList.contains('ad-showing') || mp.classList.contains('ad-interrupting') : false,
            images: q ? q.totalVideoFrames - q.droppedVideoFrames : v?.webkitDecodedFrameCount,
            pause: v ? v.paused : null, t: v ? v.currentTime : null, w: v ? v.videoWidth : 0,
            erreur: (document.querySelector('.ytp-error') || {}).innerText || null,
            bloqueur: !!document.querySelector('ytd-enforcement-message-view-model'), sante });
        })()
        """;
    Console.WriteLine($"{"vidéo",-13} {"verdict",-8} {"lu",6} {"image",9}  détail");
    foreach (var video in videos)
    {
        var target = await Send("Target.createTarget", new { url = "about:blank" });
        string targetId = target["targetId"]!.ToString();
        string session = (await Send("Target.attachToTarget", new { targetId, flatten = true }))["sessionId"]!.ToString();
        await Send("Network.enable", null, session);
        // Refus des cookies non essentiels : la page de consentement européenne ne s'affiche pas.
        await Send("Network.setCookie", new { name = "SOCS", value = "CAI", domain = ".youtube.com", path = "/", secure = true }, session);
        await Send("Page.enable", null, session);
        await Send("Performance.enable", null, session);
        await Send("Page.addScriptToEvaluateOnNewDocument", new {
            source = "const tickAstra = () => {if([...document.querySelectorAll('video')].some(v=>!v.paused && v.videoWidth && v.currentTime>0)) window.__firstPlaying = performance.now(); else if(performance.now()<30000) setTimeout(tickAstra,100)}; tickAstra()"
        }, session);
        var address = video.StartsWith("shorts/") || video.EndsWith("/live") ? video : "watch?v=" + video;
        await Send("Page.navigate", new { url = "https://www.youtube.com/" + address }, session);
        var mesures = new List<JsonNode>();
        for (int s = 0; s < secondes; s += 2)
        {
            await Task.Delay(2000);
            try
            {
                if (video == "LXb3EKWsInQ" && s == 2)
                    await Send("Runtime.evaluate", new { expression = "document.querySelector('#movie_player')?.setPlaybackQualityRange?.('hd2160','hd2160')" }, session);
                var r = await Send("Runtime.evaluate", new { expression = sonde, returnByValue = true }, session);
                if (r["result"]?["value"]?.ToString() is string json) mesures.Add(JsonNode.Parse(json)!);
            }
            catch (Exception) { /* page en cours de chargement */ }
        }
        var metrics = (await Send("Performance.getMetrics", null, session))["metrics"]!.AsArray();
        double Metric(string name) => metrics.FirstOrDefault(x => x?["name"]?.ToString() == name)?["value"]?.GetValue<double>() ?? 0;
        var last = mesures.LastOrDefault();
        Console.WriteLine($"  JS {Metric("JSHeapUsedSize")/1048576:F1} Mio, tâches {Metric("TaskDuration"):F2}s, première peinture {last?["startup"]} ms, lecture {last?["playing"]} ms, direct={last?["live"]}, playlist={last?["playlist"]}, Shorts={last?["shorts"]}, qualité={last?["quality"]}, hauteur={last?["h"]}, stats={last?["sante"]?["stats"]?.ToJsonString()}");
        await Send("Target.closeTarget", new { targetId });
        var (ok, detail, lu, image) = Juge(mesures, extension != null);
        if (video.StartsWith("shorts/") && last?["shorts"]?.GetValue<bool>() != true ||
            video.Contains("&list=") && last?["playlist"]?.GetValue<bool>() != true ||
            video.EndsWith("/live") && last?["live"]?.GetValue<bool>() != true ||
            video == "LXb3EKWsInQ" && (last?["h"]?.GetValue<int>() ?? 0) < 2160)
        {
            ok = false;
            detail += " — scénario demandé non atteint";
        }
        if (video == "LXb3EKWsInQ" || !ok)
            Console.WriteLine(string.Join(" | ", mesures.Select(x => $"{x["t"]?.GetValue<double>():F1}s {x["h"]}p images={x["images"]} état={x["ready"]} incidents={x["sante"]?["stats"]?["incidents"]}")));
        if (!ok) {
            echecs++;
            Console.WriteLine($"  {last?["title"]} {last?["status"]} {last?["reason"]} {last?["videos"]?.ToJsonString()}");
        }
        Console.WriteLine($"{video,-13} {(ok ? "OK" : "ÉCHEC"),-8} {lu,5:0.0}s {image,9}  {detail}");
    }

    // Recherche : les résultats s'affichent (les données de la page sont élaguées par page.js) et aucune pub n'est visible.
    {
        var target = await Send("Target.createTarget", new { url = "about:blank" });
        string targetId = target["targetId"]!.ToString();
        string session = (await Send("Target.attachToTarget", new { targetId, flatten = true }))["sessionId"]!.ToString();
        await Send("Network.enable", null, session);
        await Send("Network.setCookie", new { name = "SOCS", value = "CAI", domain = ".youtube.com", path = "/", secure = true }, session);
        await Send("Page.navigate", new { url = "https://www.youtube.com/results?search_query=musique" }, session);
        await Task.Delay(9000);
        const string recherche = """
            JSON.stringify({ resultats: document.querySelectorAll('ytd-video-renderer, yt-lockup-view-model').length,
              pubs: [...document.querySelectorAll('ytd-ad-slot-renderer, ytd-search-pyv-renderer, ytd-promoted-sparkles-web-renderer')].filter((e) => e.offsetParent).length })
            """;
        var r = await Send("Runtime.evaluate", new { expression = recherche, returnByValue = true }, session);
        if (extensionId != null && args.Contains("--panneau"))
        {
            var popup = await Send("Target.createTarget", new { url = $"chrome-extension://{extensionId}/panneau.html", background = true });
            string popupId = popup["targetId"]!.ToString();
            string ui = (await Send("Target.attachToTarget", new { targetId = popupId, flatten = true }))["sessionId"]!.ToString();
            await Task.Delay(1500);
            const string appliquer = """
                (async () => {
                  const input = document.getElementById('regles');
                  input.value = '{"badges":[],"cles":["testPromoRenderer"]}';
                  await document.getElementById('appliquer').onclick();
                  input.value = '{"badges":[],"cles":[".*"]}';
                  await document.getElementById('appliquer').onclick();
                  return !document.getElementById('youtube').hidden &&
                    document.getElementById('mesures').textContent.includes('lectures') &&
                    (await chrome.storage.local.get('reglesYT')).reglesYT.cles[0] === 'testPromoRenderer';
                })()
                """;
            async Task<bool> Verifie(string contexte, string expression) =>
                (await Send("Runtime.evaluate", new { expression, awaitPromise = true, returnByValue = true }, contexte))["result"]?["value"]?.ToString() == "true";
            bool visible = await Verifie(ui, appliquer);
            const string filtre = """
                JSON.parse(JSON.stringify({items:[{testPromoRenderer:{}},{videoRenderer:{}}],pad:'x'.repeat(250)})).items.length
                """;
            await Task.Delay(500);
            bool actif = await Verifie(session, filtre + " === 1");
            await Verifie(ui, "document.getElementById('origine').onclick().then(()=>true)");
            await Task.Delay(500);
            bool restaure = await Verifie(session, filtre + " === 2");
            Console.WriteLine($"Panneau et validation={visible}, règle appliquée={actif}, réinitialisation={restaure}");
            // Interrupteur « Méthodes iPhone » : la page ouverte suit aussitôt, dans les deux sens.
            string Bascule(string voulu) => $"(async () => {{ const c = document.getElementById('iphone'); c.checked = {voulu}; await c.onchange(); return (await chrome.storage.local.get('iphoneYT')).iphoneYT === {voulu}; }})()";
            const string sans = "!!JSON.parse(sessionStorage.getItem('astraYtSante2') || '{}').sansIphone";
            bool demande = await Verifie(ui, Bascule("false"));
            await Task.Delay(500);
            bool coupe = await Verifie(session, sans) && await Verifie(ui, "document.getElementById('yt').textContent.includes('coupées par vous')");
            demande &= await Verifie(ui, Bascule("true"));
            await Task.Delay(500);
            bool remis = await Verifie(session, "!" + sans);
            Console.WriteLine($"Méthodes iPhone : réglage enregistré={demande}, coupées dans la page={coupe}, remises={remis}");
            if (!demande || !coupe || !remis) echecs++;
            if (!visible || !actif || !restaure) echecs++;
            await Send("Target.closeTarget", new { targetId = popupId });
        }
        await Send("Target.closeTarget", new { targetId });
        var j = JsonNode.Parse(r["result"]?["value"]?.ToString() ?? "{}")!;
        int resultats = j["resultats"]?.GetValue<int>() ?? 0, pubs = j["pubs"]?.GetValue<int>() ?? 0;
        bool ok = resultats > 0 && pubs == 0;
        if (!ok) echecs++;
        Console.WriteLine($"{"recherche",-13} {(ok ? "OK" : "ÉCHEC"),-8} {resultats,6} résultats, {pubs} pub(s) visible(s)");
    }
}
catch (Exception ex) { Console.Error.WriteLine("Contrôle interrompu : " + ex.Message); echecs = Math.Max(echecs, 1); }
finally
{
    try { await Send("Browser.close").WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception) { /* déjà fermé */ }
    try { if (!process.WaitForExit(10000)) process.Kill(true); } catch (Exception) { /* déjà fermé */ }
    for (int k = 0; k < 10; k++) { try { Directory.Delete(profil, true); break; } catch (IOException) { Thread.Sleep(500); } }
}
Console.WriteLine(echecs == 0 ? "Tout est bon." : $"{echecs} vidéo(s) en échec.");
return echecs;

// Une vidéo est bonne si page.js est chargé (avec l'extension), si le temps a avancé d'au moins 8 s, si une image est
// suivie de nouvelles images, sans pub détectée aux relevés, ni erreur ni message anti-bloqueur.
static (bool Ok, string Detail, double Lu, string Image) Juge(List<JsonNode> m, bool avecExtension)
{
    if (m.Count == 0) return (false, "page muette (aucune mesure)", 0, "-");
    var fin = m[^1];
    var temps = m.Select(x => x["t"]?.GetValue<double?>()).Where(x => x != null).Select(x => x!.Value).ToList();
    double lu = temps.Count > 1 ? temps[^1] - temps.Min() : 0;
    int largeur = fin["w"]?.GetValue<int>() ?? 0;
    string image = largeur > 0 ? $"{largeur} px" : "noire";
    var problemes = new List<string>();
    if (avecExtension && fin["ext"]?.GetValue<bool>() != true) problemes.Add("page.js absent ou en erreur");
    if (lu < 8) problemes.Add($"lecture figée ({lu:0.0} s lues)");
    if (largeur == 0) problemes.Add("aucune image décodée");
    var recent = m.TakeLast(3).First();
    if ((fin["images"]?.GetValue<long>() ?? 0) <= (recent["images"]?.GetValue<long>() ?? 0))
        problemes.Add("images figées ou compteur indisponible");
    if (fin["pause"]?.GetValue<bool>() == true || (fin["t"]?.GetValue<double>() ?? 0) <= (recent["t"]?.GetValue<double>() ?? 0))
        problemes.Add("lecture arrêtée en fin de test");
    if (m.Any(x => x["pub"]?.GetValue<bool>() == true)) problemes.Add("pub détectée");
    if (fin["erreur"]?.ToString() is { Length: > 0 } e) problemes.Add("erreur du lecteur : " + e.Replace('\n', ' '));
    if (fin["bloqueur"]?.GetValue<bool>() == true) problemes.Add("message anti-bloqueur");
    if (fin["sante"] is JsonObject s)
        foreach (var couche in new[] { "relais", "recup" })
            if (s[couche]?["coupe"]?.GetValue<bool>() == true) problemes.Add($"{couche} mis à l'écart ({s[couche]!["raison"]})");
    var stats = fin["sante"] as JsonObject;
    return (problemes.Count == 0, problemes.Count == 0 ? $"lecture normale, aucune pub observée, relais={stats?["relais"]?["ok"]}, récupération={stats?["recup"]?["ok"]}" : string.Join(", ", problemes), lu, image);
}

static string? FindExtension()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
    {
        string candidate = Path.Combine(dir.FullName, "AstraHub", "Assets", "astrablocker");
        if (File.Exists(Path.Combine(candidate, "manifest.json"))) return candidate;
    }
    return null;
}
