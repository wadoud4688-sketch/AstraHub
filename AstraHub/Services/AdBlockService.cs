using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Anti-pub par filtrage DNS local : les domaines publicitaires des listes actives sont redirigés vers 0.0.0.0
/// dans un bloc balisé du fichier hosts de Windows. Le reste du fichier n'est jamais modifié.
/// </summary>
public class AdBlockService
{
    private const string BeginMark = "# >>> AstraHub AdBlock DEBUT";
    private const string EndMark = "# <<< AstraHub AdBlock FIN";
    public const int MaxDomains = 150_000;
    public const string SuggestedListUrl = "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts";

    private static readonly Regex DomainRx = new(@"^(?=.{4,253}$)([a-z0-9_]([a-z0-9_-]{0,61}[a-z0-9_])?\.)+[a-z][a-z0-9-]{1,62}$", RegexOptions.Compiled);
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "localhost", "localhost.localdomain", "local", "broadcasthost", "ip6-localhost", "ip6-loopback", "0.0.0.0" };

    public static string HostsPath => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
    private static string WhitelistFile => Path.Combine(AppPaths.AdBlock, "whitelist.txt");
    private static string FileOf(BlockList l) => Path.Combine(AppPaths.AdBlock, l.File);

    /// <summary>Crée la liste de base et la liste personnalisée au premier lancement.</summary>
    public void EnsureDefaults(SecurityOptions o)
    {
        if (!o.Lists.Any(l => l.File == "base.txt"))
            o.Lists.Insert(0, new BlockList { Name = "Liste de base AstraHub", File = "base.txt", BuiltIn = true, Enabled = true });
        if (!o.Lists.Any(l => l.File == "custom.txt"))
            o.Lists.Add(new BlockList { Name = "Ma liste personnalisée", File = "custom.txt", BuiltIn = true, Enabled = true });
        string basePath = Path.Combine(AppPaths.AdBlock, "base.txt");
        if (!File.Exists(basePath)) File.WriteAllText(basePath, DefaultBlockList.Text);
        string custom = Path.Combine(AppPaths.AdBlock, "custom.txt");
        if (!File.Exists(custom)) File.WriteAllText(custom, "# Un domaine par ligne, par exemple :\r\n# pub.exemple.com\r\n");
        if (!File.Exists(WhitelistFile)) File.WriteAllText(WhitelistFile, "# Domaines à ne jamais bloquer (un par ligne)\r\n");
        foreach (var l in o.Lists) l.Count = SafeCount(l);
    }

    private static int SafeCount(BlockList l)
    {
        try { return File.Exists(FileOf(l)) ? ParseDomains(File.ReadAllText(FileOf(l))).Count : 0; } catch { return 0; }
    }

    // ───────────── Listes ─────────────
    public string ReadList(BlockList l) => File.Exists(FileOf(l)) ? File.ReadAllText(FileOf(l)) : "";

    public void WriteList(BlockList l, string text)
    {
        File.WriteAllText(FileOf(l), text);
        l.Count = ParseDomains(text).Count;
    }

    public string ReadWhitelist() => File.Exists(WhitelistFile) ? File.ReadAllText(WhitelistFile) : "";
    public void WriteWhitelist(string text) => File.WriteAllText(WhitelistFile, text);

    public void ResetBaseList(BlockList l) => WriteList(l, DefaultBlockList.Text);

    public BlockList ImportText(string name, string text, string sourceUrl = "")
    {
        var domains = ParseDomains(text);
        if (domains.Count == 0) throw new InvalidOperationException("Aucun domaine valide trouvé dans cette liste.");
        if (domains.Count > MaxDomains) domains = domains.Take(MaxDomains).ToList();
        var list = new BlockList { Name = name, File = "liste_" + Guid.NewGuid().ToString("N")[..8] + ".txt", SourceUrl = sourceUrl, Enabled = true };
        File.WriteAllLines(FileOf(list), domains);
        list.Count = domains.Count;
        return list;
    }

    public async Task<BlockList> ImportUrlAsync(string name, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Adresse invalide : une URL https:// est attendue.");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        string text = await http.GetStringAsync(uri);
        return ImportText(name, text, url);
    }

    public void DeleteList(BlockList l)
    {
        try { File.Delete(FileOf(l)); } catch { }
    }

    /// <summary>Extrait les domaines d'un texte (formats : hosts « 0.0.0.0 domaine », domaine seul, « ||domaine^ »).</summary>
    public static List<string> ParseDomains(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw;
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            line = line.Trim().ToLowerInvariant();
            if (line.Length == 0 || line[0] == '!' || line[0] == '[') continue;
            string candidate;
            if (line.StartsWith("||", StringComparison.Ordinal))
            {
                int end = line.IndexOfAny(RuleEnd, 2);
                candidate = end < 0 ? line[2..] : line[2..end];
            }
            else
            {
                string[] parts = line.Split(Blanks, StringSplitOptions.RemoveEmptyEntries);
                candidate = parts.Length >= 2 && (parts[0] is "0.0.0.0" or "127.0.0.1" or "::" or "::1" or "0") ? parts[1] : parts[0];
            }
            candidate = candidate.Trim('.');
            if (Reserved.Contains(candidate) || !DomainRx.IsMatch(candidate)) continue;
            if (set.Add(candidate)) result.Add(candidate);
        }
        return result;
    }

    // Séparateurs partagés (listes de dizaines de milliers de lignes : pas d'allocation par ligne).
    private static readonly char[] RuleEnd = { '^', '/', '$' };
    private static readonly char[] Blanks = { ' ', '\t' };

    /// <summary>
    /// Jamais dans le fichier hosts, quelle que soit la liste (téléchargée, personnalisée ou apprise par AstraBlocker) :
    /// mises à jour de Windows, Microsoft Defender et SmartScreen, vérification des certificats, éditeurs d'antivirus.
    /// Un programme malveillant, ou une liste piégée, ne peut pas se servir de l'anti-pub d'AstraHub (qui écrit le fichier
    /// hosts en administrateur) pour couper l'antivirus ou les mises à jour de sécurité.
    /// </summary>
    private static readonly HashSet<string> SecurityDomains = new(StringComparer.Ordinal)
    {
        // Windows Update, Microsoft Defender, SmartScreen
        "update.microsoft.com", "windowsupdate.com", "windowsupdate.microsoft.com", "delivery.mp.microsoft.com", "download.microsoft.com",
        "definitionupdates.microsoft.com", "wdcp.microsoft.com", "wdcpalt.microsoft.com", "wd.microsoft.com", "smartscreen.microsoft.com",
        "smartscreen-prod.microsoft.com", "urs.microsoft.com", "security.microsoft.com", "endpoint.security.microsoft.com",
        // Certificats : révocation et chaînes de confiance
        "crl.microsoft.com", "mscrl.microsoft.com", "msocsp.com", "digicert.com", "lencr.org", "letsencrypt.org", "pki.goog",
        "globalsign.com", "globalsign.net", "sectigo.com", "usertrust.com", "comodoca.com", "entrust.net", "verisign.com",
        "identrust.com", "amazontrust.com",
        // Antivirus
        "malwarebytes.com", "mbamupdates.com", "kaspersky.com", "kaspersky-labs.com", "eset.com", "avast.com", "avg.com",
        "bitdefender.com", "bitdefender.net", "norton.com", "symantec.com", "nortonlifelock.com", "mcafee.com", "sophos.com",
        "trendmicro.com", "f-secure.com", "withsecure.com", "gdatasoftware.com", "drweb.com", "emsisoft.com", "avira.com",
        "virustotal.com", "hitmanpro.com",
    };

    /// <summary>Le domaine (ou un domaine dont il dépend) sert à la sécurité de Windows : jamais bloqué.</summary>
    public static bool NeverBlock(string domain)
    {
        string d = domain;
        while (true)
        {
            if (SecurityDomains.Contains(d)) return true;
            int dot = d.IndexOf('.');
            if (dot < 0) return false;
            d = d[(dot + 1)..];
        }
    }

    public List<string> BuildDomains(SecurityOptions o)
    {
        var white = new HashSet<string>(ParseDomains(ReadWhitelist()), StringComparer.Ordinal);
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in o.Lists.Where(l => l.Enabled))
            foreach (string d in ParseDomains(ReadList(l)))
                if (!white.Contains(d) && !NeverBlock(d)) set.Add(d);
        return set.OrderBy(d => d, StringComparer.Ordinal).Take(MaxDomains).ToList();
    }

    // ───────────── Fichier hosts ─────────────
    public int ActiveCount()
    {
        try
        {
            bool inside = false; int n = 0;
            foreach (string line in File.ReadLines(HostsPath))
            {
                if (line.StartsWith(BeginMark, StringComparison.Ordinal)) inside = true;
                else if (line.StartsWith(EndMark, StringComparison.Ordinal)) inside = false;
                else if (inside && line.StartsWith("0.0.0.0 ", StringComparison.Ordinal)) n++;
            }
            return n;
        }
        catch { return 0; }
    }

    public bool IsActive => ActiveCount() > 0;

    public (bool ok, string message) Enable(SecurityOptions o)
    {
        var domains = BuildDomains(o);
        if (domains.Count == 0) return (false, "Aucun domaine à bloquer : activez au moins une liste.");
        var block = new StringBuilder();
        block.Append(BeginMark).Append(" (bloc géré automatiquement, ne pas modifier)\r\n");
        foreach (string d in domains) block.Append("0.0.0.0 ").Append(d).Append("\r\n");
        block.Append(EndMark).Append("\r\n");
        var result = RewriteHosts(block.ToString());
        return result.ok ? (true, $"Anti-pub actif : {domains.Count:N0} domaines bloqués.") : result;
    }

    public (bool ok, string message) Disable()
    {
        var result = RewriteHosts("");
        return result.ok ? (true, "Anti-pub désactivé : fichier hosts remis en l'état.") : result;
    }

    /// <summary>
    /// Retourne le contenu de hosts avec le bloc AstraHub remplacé par <paramref name="block"/> (vide = retiré).
    /// Tout ce qui est hors du bloc balisé est conservé à l'identique.
    /// </summary>
    public static string MergeBlock(string original, string block)
    {
        var kept = new StringBuilder();
        bool inside = false;
        foreach (string line in original.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.StartsWith(BeginMark, StringComparison.Ordinal)) { inside = true; continue; }
            if (line.StartsWith(EndMark, StringComparison.Ordinal)) { inside = false; continue; }
            if (!inside) kept.Append(line).Append("\r\n");
        }
        string content = kept.ToString().TrimEnd('\r', '\n') + "\r\n";
        if (block.Length > 0) content += "\r\n" + block;
        return content;
    }

    /// <summary>Décode hosts en conservant son encodage (UTF-8 avec ou sans BOM, sinon ANSI octet pour octet).</summary>
    private static (string text, Encoding encoding) Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(true));
        try { return (new UTF8Encoding(false, true).GetString(bytes), new UTF8Encoding(false)); }
        catch (DecoderFallbackException) { return (Encoding.Latin1.GetString(bytes), Encoding.Latin1); }
    }

    private static (bool ok, string message) RewriteHosts(string block)
    {
        if (!Admin.IsElevated) return (false, "Droits administrateur requis pour modifier le fichier hosts.");
        try
        {
            string hosts = HostsPath;
            byte[] originalBytes = File.Exists(hosts) ? File.ReadAllBytes(hosts) : Array.Empty<byte>();
            var (original, encoding) = Decode(originalBytes);
            bool hadBlock = original.Contains(BeginMark);
            if (!hadBlock && block.Length == 0) return (true, "");   // rien à retirer : on ne touche pas au fichier

            // Copie octet pour octet du fichier tel qu'il était sans notre bloc, rafraîchie à chaque activation.
            string backup = Path.Combine(AppPaths.AdBlock, "hosts.origine.bak");
            if (!hadBlock) File.WriteAllBytes(backup, originalBytes);

            string content = MergeBlock(original, block);
            byte[] output = encoding.GetPreamble().Concat(encoding.GetBytes(content)).ToArray();
            // Désactivation : si rien d'autre n'a changé depuis l'activation, on remet le fichier d'origine à l'octet près.
            if (block.Length == 0 && File.Exists(backup))
            {
                byte[] saved = File.ReadAllBytes(backup);
                if (MergeBlock(Decode(saved).text, "") == content) output = saved;
            }

            FileAttributes? attrs = File.Exists(hosts) ? File.GetAttributes(hosts) : null;
            if (attrs is FileAttributes a && a.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(hosts, a & ~FileAttributes.ReadOnly);
            File.WriteAllBytes(hosts, output);
            if (attrs is FileAttributes b && b.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(hosts, b);

            ProcessUtil.RunHidden(Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns");
            return (true, "");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, "Écriture du fichier hosts refusée (antivirus ou protection du fichier hosts active ?).");
        }
        catch (Exception e)
        {
            Log.Error("Fichier hosts", e);
            return (false, "Échec de la mise à jour du fichier hosts : " + e.Message);
        }
    }
}

/// <summary>
/// Liste de base : hôtes publicitaires et de pistage publicitaire très répandus.
/// Aucun domaine Microsoft (les bloquer dans hosts déclenche des alertes Windows Defender).
/// </summary>
public static class DefaultBlockList
{
    public const string Text = @"# Liste de base AstraHub - régies publicitaires courantes (un hôte par ligne)
# Google Ads / DoubleClick
doubleclick.net
ad.doubleclick.net
adclick.g.doubleclick.net
cm.g.doubleclick.net
googleads.g.doubleclick.net
googleads4.g.doubleclick.net
m.doubleclick.net
mediavisor.doubleclick.net
pubads.g.doubleclick.net
securepubads.g.doubleclick.net
static.doubleclick.net
stats.g.doubleclick.net
googlesyndication.com
pagead2.googlesyndication.com
tpc.googlesyndication.com
afs.googlesyndication.com
ade.googlesyndication.com
video-ad-stats.googlesyndication.com
googleadservices.com
www.googleadservices.com
pagead2.googleadservices.com
partner.googleadservices.com
googletagservices.com
www.googletagservices.com
adservice.google.com
adservice.google.fr
adservice.google.be
adservice.google.ch
adservice.google.ca
# Amazon
amazon-adsystem.com
aax.amazon-adsystem.com
aax-eu.amazon-adsystem.com
c.amazon-adsystem.com
s.amazon-adsystem.com
z-na.amazon-adsystem.com
fls-na.amazon-adsystem.com
# Criteo
static.criteo.net
bidder.criteo.com
dis.criteo.com
gum.criteo.com
sslwidget.criteo.com
widget.criteo.com
# Taboola / Outbrain / contenus sponsorisés
cdn.taboola.com
trc.taboola.com
images.taboola.com
api.taboola.com
nr.taboola.com
widgets.outbrain.com
odb.outbrain.com
log.outbrain.com
amplify.outbrain.com
tr.outbrain.com
mgid.com
www.mgid.com
servicer.mgid.com
jsc.mgid.com
trends.revcontent.com
cdn.revcontent.com
labs-cdn.revcontent.com
# Places de marché publicitaires
adnxs.com
ib.adnxs.com
secure.adnxs.com
acdn.adnxs.com
prebid.adnxs.com
fastlane.rubiconproject.com
pixel.rubiconproject.com
ads.rubiconproject.com
optimized-by.rubiconproject.com
eus.rubiconproject.com
ads.pubmatic.com
image6.pubmatic.com
hbopenbid.pubmatic.com
simage2.pubmatic.com
t.pubmatic.com
rtb.openx.net
u.openx.net
us-u.openx.net
as.casalemedia.com
ssum.casalemedia.com
htlb.casalemedia.com
dsum-sec.casalemedia.com
x.bidswitch.net
tlx.3lift.com
eb2.3lift.com
ib.3lift.com
ads.yieldmo.com
btlr.sharethrough.com
contextual.media.net
static.media.net
ap.lijit.com
ce.lijit.com
g2.gumgum.com
ssc.33across.com
bh.contextweb.com
ad.yieldlab.net
search.spotxchange.com
sync.search.spotxchange.com
ads.stickyadstv.com
a.teads.tv
t.teads.tv
cdn.teads.tv
sync.teads.tv
www8.smartadserver.com
ced.sascdn.com
track.adform.net
adx.adform.net
s1.adform.net
bs.serving-sys.com
ds.serving-sys.com
a.tribalfusion.com
s.tribalfusion.com
ads.yahoo.com
adserver.adtech.advertising.com
pixel.advertising.com
# Reciblage et mesure publicitaire
d.adroll.com
s.adroll.com
pixel.mathtag.com
sync.mathtag.com
d.turn.com
ad.turn.com
idsync.rlcdn.com
match.adsrvr.org
insight.adsrvr.org
js.adsrvr.org
dpm.demdex.net
tags.bluekai.com
stags.bluekai.com
cdn.krxd.net
beacon.krxd.net
pixel.tapad.com
cm.everesttech.net
load.exelator.com
z.moatads.com
px.moatads.com
geo.moatads.com
mb.moatads.com
b.scorecardresearch.com
sb.scorecardresearch.com
pixel.quantserve.com
secure.quantserve.com
rules.quantcount.com
pixel.adsafeprotected.com
static.adsafeprotected.com
fw.adsafeprotected.com
cdn.doubleverify.com
tps.doubleverify.com
rtb0.doubleverify.com
# Réseaux sociaux (serveurs de pubs uniquement)
an.facebook.com
static.ads-twitter.com
ads-api.twitter.com
ads.linkedin.com
ads.pinterest.com
ads.tiktok.com
ads-api.tiktok.com
analytics.tiktok.com
# Pop-ups / pop-unders agressifs
popads.net
www.popads.net
serve.popads.net
c1.popads.net
popcash.net
www.popcash.net
cdn.popcash.net
propellerads.com
www.propellerads.com
ad.propellerads.com
adsterra.com
www.adsterra.com
exoclick.com
www.exoclick.com
main.exoclick.com
syndication.exoclick.com
static.exoclick.com
juicyads.com
www.juicyads.com
adserver.juicyads.com
# Publicités dans les jeux et applications
unityads.unity3d.com
adserver.unityads.unity3d.com
webview.unityads.unity3d.com
config.unityads.unity3d.com
auction.unityads.unity3d.com
ads30.adcolony.com
adc3-launch.adcolony.com
events3alt.adcolony.com
wd.adcolony.com
d.applovin.com
rt.applovin.com
ms.applovin.com
api.vungle.com
ads.api.vungle.com
live.chartboost.com
";
}
