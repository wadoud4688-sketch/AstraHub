using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Profil « Auto IA » pour un écran. Hdr : HDR pour les jeux HDR (true), SDR partout même pour eux (false), écran non jugé
/// (null : HDR laissé tel quel). Le bureau et les jeux SDR sont toujours en SDR dès que l'écran est jugé (<see cref="Sdr"/>).
/// WideGamut : couleurs plus larges que le sRGB. Why : le choix et sa raison. Advice : réglages à reporter dans
/// l'étalonnage HDR des jeux HDR. Peak / Black / FullFrame : luminances annoncées par l'écran (EDID) ; Calibrated : crête
/// de l'étalonnage HDR de Windows. Checks : bilan de chaque maillon de l'affichage.
/// </summary>
public sealed record FidelityPlan(string Screen, HdrDisplay? Display, bool? Hdr, bool WideGamut, List<string> Why, string? Advice,
    double? Peak, double? Black, double? FullFrame, double? Calibrated, string Calibration, double? P3, bool Oled)
{
    /// <summary>Bureau et jeux SDR en SDR : dès que l'écran est jugé, ou s'il est déjà en SDR.</summary>
    public bool Sdr => Hdr != null || Display?.Active != true;
    public List<FidelityCheck> Checks { get; init; } = new();
}

/// <summary>Un maillon de l'affichage. State : 0 bon, 1 réglé par Fidèle, 2 à faire soi-même, 3 information.</summary>
public sealed record FidelityCheck(string Area, string Title, int State, string Detail);

/// <summary>
/// Ce qui a été lu pour le bilan : étalonnage HDR de Windows, HDR automatique, netteté et couleurs du pilote AMD (−1 / null :
/// pas de pilote AMD), réglages du moniteur (null : pas de DDC/CI). *Fixed / MonitorBefore : changé par Fidèle (valeur d'avant).
/// </summary>
public sealed record FidelityFacts(HdrColor.Calibration? Cal, string CalName, string? AutoHdr, bool AutoHdrFixed,
    int Sharpening, bool SharpeningFixed, int? Saturation, int? Hue, bool WideFixed, MonitorVcp? Monitor, Dictionary<byte, uint> MonitorBefore);

/// <summary>
/// Profil « Auto IA » (identifiant « fidele ») : chaque contenu affiché comme ses développeurs l'ont prévu, d'après ce que l'écran annonce (EDID),
/// l'étalonnage HDR de Windows, le signal de la carte graphique et les réglages du moniteur (DDC/CI). Sans sonde, AstraHub
/// ne mesure pas la lumière : il règle chaque maillon sur la référence.
///  • Les jeux SDR et le bureau sont faits pour le SDR (sRGB, gamma 2.2, blanc D65) : en HDR, Windows les affiche avec
///    une autre courbe (noirs délavés). Ils restent donc en SDR ; sur un écran à large gamut, la gestion automatique des
///    couleurs de Windows les ramène au sRGB.
///  • Les jeux HDR passent en HDR dès leur démarrage (avant, s'ils sont lancés depuis AstraHub ; sinon une à deux
///    secondes après), si l'écran le montre vraiment (600 nits et plus, ou noirs profonds type OLED dès 400 nits). Un jeu
///    HDR est reconnu à ses propres réglages, ou au choix retenu quand l'utilisateur bascule le HDR pendant la partie.
///  • Aucune retouche : ni AstraHub, ni le pilote (couleurs neutres, netteté Radeon coupée), ni le HDR automatique.
///  • Moniteur : préréglage 6500 K et gamma 2.2 (codes MCCS standard), s'ils sont décalés et que le moniteur les propose.
/// </summary>
public static class PictureFidelity
{
    public const double TrueHdrNits = 600, DeepBlackNits = 0.005, OledHdrNits = 400;
    /// <summary>Blanc de référence des contenus HDR (ITU-R BT.2408).</summary>
    public const double PaperWhiteNits = 203;
    public const byte VcpPreset = 0x14, VcpGamma = 0x72, VcpSharpness = 0x87;

    public static readonly double[][] Srgb = { new[] { 0.64, 0.33 }, new[] { 0.30, 0.60 }, new[] { 0.15, 0.06 } };
    public static readonly double[][] P3 = { new[] { 0.68, 0.32 }, new[] { 0.265, 0.69 }, new[] { 0.15, 0.06 } };

    /// <param name="range">Valeurs DXGI, si l'écran n'annonce rien dans son EDID.</param>
    /// <param name="calibrated">Crête de l'étalonnage HDR de Windows (application « Étalonnage HDR ») et nom du profil.</param>
    public static FidelityPlan Analyze(HdrDisplay? d, EdidInfo? e, HdrRange? range = null, double? calibrated = null, string calibration = "")
    {
        var why = new List<string>();
        if (d == null) return new FidelityPlan("Écran", null, null, false, new() { "Aucun écran actif détecté : rien n'est changé." }, null, null, null, null, null, "", null, false);
        string screen = e?.Model is { Length: > 0 } m ? m : d.Name;
        double? peak = e?.MaxNits ?? (range is { Peak: > 80 } ? range.Peak : null);
        double? black = e?.MaxNits != null ? e.MinNits : range?.Min;
        double? full = e?.MaxAverageNits ?? (range is { FullFrame: > 80 } ? range.FullFrame : null);
        bool oled = black is double b && b <= DeepBlackNits && peak != null;
        double[][]? panel = e != null ? new[] { e.Red, e.Green, e.Blue }
            : range != null && range.Red[1] > 0.01 ? new[] { new double[] { range.Red[0], range.Red[1] }, new double[] { range.Green[0], range.Green[1] }, new double[] { range.Blue[0], range.Blue[1] } } : null;
        double? p3 = panel == null ? null : Coverage(panel, P3);
        double? srgbArea = panel == null ? null : Area(panel) / Area(Srgb);
        bool wide = p3 is >= 0.85 || srgbArea is >= 1.15;

        bool? hdr;
        if (!d.Supported)
        {
            hdr = null;
            why.Add("Écran SDR : tout reste en SDR, l'affichage prévu par les jeux sur un écran classique.");
        }
        else if (peak is not double top)
        {
            hdr = null;
            why.Add("L'écran n'annonce pas sa luminosité HDR : le HDR est laissé tel quel.");
        }
        else if (top >= TrueHdrNits || oled && top >= OledHdrNits)
        {
            hdr = true;
            why.Add($"Vrai HDR ({top:0} nits annoncés{(oled ? ", noirs profonds OLED" : "")}) : l'écran passe en HDR dès qu'un jeu HDR démarre (depuis AstraHub, Steam ou ailleurs) et revient en SDR à sa fermeture.");
            why.Add("Le bureau, les vidéos et les jeux SDR restent en SDR : ils sont faits pour lui, et Windows les délave en HDR (noirs grisâtres).");
        }
        else
        {
            hdr = false;
            why.Add($"HDR d'entrée de gamme ({top:0} nits{(oled ? "" : ", noirs grisâtres")}) : SDR partout, même pour les jeux HDR, dont le HDR serait écrasé et délavé sur cet écran.");
        }

        var plan = new FidelityPlan(screen, d, hdr, wide, why, null, peak, black, full, calibrated, calibration, p3, oled);
        double? target = calibrated ?? peak;
        if (hdr == true && target is double t)
        {
            string source = calibrated != null
                ? peak is double p && Math.Abs(p - t) > 50 ? $" (votre étalonnage Windows ; l'écran annonce {p:0} nits)" : " (votre étalonnage Windows)"
                : " (annoncée par l'écran)";
            plan = plan with
            {
                Advice = $"Luminosité maximale {Math.Round(t / 10) * 10:0} nits{source} · blanc papier / interface {PaperWhiteNits:0} nits (référence BT.2408) · point noir au plus bas"
                    + (oled ? " (noir parfait)" : "") + "."
            };
        }
        return plan;
    }

    // ───────────── Bilan de la chaîne d'affichage ─────────────
    public static List<FidelityCheck> Checks(FidelityPlan plan, FidelityFacts f)
    {
        var list = new List<FidelityCheck>();
        var d = plan.Display;
        if (d == null) return list;

        // Signal envoyé par la carte graphique
        if (d.Encoding >= 0 || d.Bits > 0)
        {
            string encoding = d.Encoding switch { 0 => "RVB 4:4:4", 1 => "YCbCr 4:4:4", 2 => "YCbCr 4:2:2", 3 => "YCbCr 4:2:0", _ => "format inconnu" };
            bool sub = d.Encoding is 2 or 3, shallow = d.Active && d.Bits is > 0 and < 10;
            list.Add(new("Signal", $"{encoding}{(d.Bits > 0 ? $", {d.Bits} bits" : "")}{(d.Active ? " en HDR" : " en SDR")}", sub || shallow ? 2 : 0,
                sub ? "couleurs sous-échantillonnées (texte et détails colorés baveux) : choisissez RVB 4:4:4 dans AMD Software › Affichage › Format des pixels (souvent limité par le câble ou la fréquence)."
                : shallow ? "8 bits en HDR : dégradés en escalier possibles. Choisissez 10 bits dans AMD Software › Affichage › Profondeur de couleur."
                : "signal complet, sans perte de couleur."));
        }

        // Windows
        if (d.Supported)
        {
            if (f.Cal == null)
                list.Add(new("Windows", "Pas d'étalonnage HDR", 3, $"les jeux HDR reçoivent les valeurs annoncées par l'écran{(plan.Peak is double pk ? $" ({pk:0} nits)" : "")}."));
            else if (!Identity(f.Cal.Matrix))
                list.Add(new("Windows", $"Étalonnage HDR « {f.CalName} »", 2, "il modifie les couleurs (curseur de saturation de l'application Étalonnage HDR) : refaites l'étalonnage sans toucher à la saturation."));
            else
                list.Add(new("Windows", $"Étalonnage HDR « {f.CalName} »", 0, f.Cal.Luts != null && !f.Cal.Luts.All(IdentityCurve)
                    ? $"couleurs neutres, courbe personnalisée conservée ; {f.Cal.Peak:0} nits transmis aux jeux HDR."
                    : $"neutre : ni couleurs ni courbe modifiées ; {f.Cal.Peak:0} nits transmis aux jeux HDR."));
            bool autoOn = PictureService.AutoHdrMaybeOn(f.AutoHdr);
            list.Add(new("Windows", autoOn ? "HDR automatique actif" : "HDR automatique coupé", autoOn ? 2 : f.AutoHdrFixed ? 1 : 0,
                autoOn ? "il invente un HDR aux jeux SDR : Windows a refusé de le couper." : f.AutoHdrFixed ? "coupé par Auto IA : les jeux SDR restent tels que prévus." : "les jeux SDR restent tels que prévus."));
        }
        if (plan.Sdr && !d.Active)
        {
            string gamut = plan.P3 is double c ? $" (≈ {Math.Min(c, 1) * 100:0} % du DCI-P3)" : "";
            if (!plan.WideGamut)
                list.Add(new("Windows", "Couleurs SDR", 0, "écran proche du sRGB : les couleurs des jeux s'affichent telles quelles."));
            else if (d.WideSupported && d.WideActive)
                list.Add(new("Windows", "Gestion automatique des couleurs", f.WideFixed ? 1 : 0, $"{(f.WideFixed ? "activée par Auto IA" : "activée")} : écran à large gamut{gamut} ramené au sRGB des jeux, sans couleurs sursaturées."));
            else if (d.WideSupported)
                list.Add(new("Windows", "Gestion automatique des couleurs", 2, $"écran à large gamut{gamut}, mais Windows a refusé de l'activer : couleurs SDR un peu sursaturées."));
            else
                list.Add(new("Windows", "Couleurs SDR un peu saturées", 2, $"écran à large gamut{gamut}, sans gestion automatique des couleurs ici : choisissez le mode sRGB dans le menu du moniteur."));
        }

        // Pilote de la carte graphique
        if (f.Sharpening >= 0)
            list.Add(new("Carte graphique", f.Sharpening == 0 ? "Netteté Radeon coupée" : "Netteté Radeon active", f.Sharpening != 0 ? 2 : f.SharpeningFixed ? 1 : 0,
                f.Sharpening != 0 ? "le pilote a refusé de la couper." : f.SharpeningFixed ? "coupée par Auto IA : le pilote n'ajoute plus de filtre à l'image." : "le pilote n'ajoute pas de filtre à l'image."));
        if (f.Saturation is int sat && f.Hue is int hue)
            list.Add(sat == 100 && hue == 0
                ? new("Carte graphique", "Couleurs du pilote neutres", 0, "saturation 100 %, nuance 0° : rien n'est ajouté.")
                : new("Carte graphique", "Couleurs du pilote modifiées", 2, $"saturation {sat} %, nuance {hue}° : le pilote a refusé de les remettre au neutre."));

        // Moniteur (DDC/CI)
        var mon = f.Monitor;
        if (mon == null)
            list.Add(new("Moniteur", "Réglages du moniteur illisibles", 3, "il ne répond pas en DDC/CI : dans son menu, choisissez 6500 K (ou sRGB) et gamma 2.2, sans netteté ajoutée."));
        else
        {
            string inHdr = d.Active ? " En HDR, le moniteur suit le signal." : "";
            // Réglage décalé mais proposé en DDC/CI : en HDR, Auto IA n'y touche pas (le moniteur suit le signal), il le
            // remet au retour en SDR ; en SDR, s'il est encore décalé, c'est que le moniteur a refusé.
            var fixable = MonitorFixes(mon).Select(x => x.Code).ToHashSet();
            string Advice(byte code, string menu) => !fixable.Contains(code) ? menu + " : il ne le propose pas en DDC/CI." + inHdr
                : d.Active ? "remis par Auto IA au retour en SDR ; en HDR, le moniteur suit le signal."
                : menu + " : le moniteur a refusé le réglage DDC/CI.";
            if (mon.Current.TryGetValue(VcpPreset, out uint preset))
            {
                bool good = preset is 1 or 5, user = preset is >= 0x0B and <= 0x0D;
                string was = f.MonitorBefore.TryGetValue(VcpPreset, out uint before) ? $"remis par Auto IA (avant : {PresetName(before)}). " : "";
                list.Add(new("Moniteur", $"Blanc : {PresetName(preset)}", good ? (was.Length > 0 ? 1 : 0) : user || d.Active && fixable.Contains(VcpPreset) ? 3 : 2,
                    good ? was + "le blanc de référence D65 des jeux et des vidéos." + inHdr
                    : user ? "réglage personnel du moniteur, conservé (il peut s'agir d'un étalonnage)." + inHdr
                    : Advice(VcpPreset, "choisissez 6500 K dans le menu du moniteur")));
            }
            if (mon.Current.TryGetValue(VcpGamma, out uint gamma))
            {
                double g = GammaOf(gamma);
                bool good = Math.Abs(g - 2.2) < 0.05;
                string was = f.MonitorBefore.TryGetValue(VcpGamma, out uint before) ? $"remis par Auto IA (avant : {GammaOf(before):0.0}). " : "";
                list.Add(new("Moniteur", $"Gamma {g:0.0}", good ? (was.Length > 0 ? 1 : 0) : d.Active && fixable.Contains(VcpGamma) ? 3 : 2,
                    good ? was + "la courbe des jeux et du bureau en SDR." + inHdr : Advice(VcpGamma, "choisissez 2.2 dans le menu du moniteur")));
            }
            if (mon.Current.TryGetValue(VcpSharpness, out uint sharp))
            {
                uint max = mon.Supported.TryGetValue(VcpSharpness, out var allowed) && allowed.Count > 0 ? allowed.Max() : 100;
                list.Add(new("Moniteur", $"Netteté du moniteur : {sharp} sur {max}", 3, "sa valeur neutre dépend du modèle (souvent 0 ou le milieu) : vérifiez dans son menu qu'elle n'est pas poussée."));
            }
            if (list.Count(c => c.Area == "Moniteur") == 0)
                list.Add(new("Moniteur", "Réglages d'image non exposés", 3, "le moniteur répond en DDC/CI mais ne donne ni son blanc ni son gamma : réglez 6500 K et gamma 2.2 dans son menu."));
        }
        return list;
    }

    /// <summary>Réglages du moniteur à remettre sur la référence : 6500 K et gamma 2.2, s'ils sont décalés et proposés.</summary>
    public static List<(byte Code, uint Value, string Label)> MonitorFixes(MonitorVcp m)
    {
        var fixes = new List<(byte, uint, string)>();
        // 02 couleurs natives, 03-04 et 06-0A autres températures ; 01 sRGB et 05 6500 K sont justes, 0B-0D réglages personnels.
        if (m.Current.TryGetValue(VcpPreset, out uint preset) && preset is 2 or 3 or 4 or (>= 6 and <= 0x0A)
            && m.Supported.TryGetValue(VcpPreset, out var presets) && presets.Contains(5))
            fixes.Add((VcpPreset, 5, "blanc 6500 K"));
        if (m.Current.TryGetValue(VcpGamma, out uint gamma) && Math.Abs(GammaOf(gamma) - 2.2) >= 0.05 && m.Supported.TryGetValue(VcpGamma, out var gammas))
        {
            uint want = gammas.Contains(0x7800) ? 0x7800u : gammas.Contains(0x78) ? 0x78u : 0;
            if (want != 0) fixes.Add((VcpGamma, want, "gamma 2.2"));
        }
        return fixes;
    }

    /// <summary>Valeur relue égale à la valeur demandée (pour le gamma, seul l'octet de la valeur compte).</summary>
    public static bool Same(byte code, uint read, uint wanted) => code == VcpGamma ? Math.Abs(GammaOf(read) - GammaOf(wanted)) < 0.05 : read == wanted;

    /// <summary>Gamma MCCS (code 72) : octet haut = gamma × 100 − 100 (0x78 → 2.2).</summary>
    public static double GammaOf(uint value) => ((value > 0xFF ? value >> 8 : value) + 100) / 100.0;

    public static string PresetName(uint preset) => preset switch
    {
        1 => "sRGB", 2 => "couleurs natives", 3 => "4000 K", 4 => "5000 K", 5 => "6500 K", 6 => "7500 K", 7 => "8200 K", 8 => "9300 K",
        9 => "10000 K", 0x0A => "11500 K", >= 0x0B and <= 0x0D => $"utilisateur {preset - 0x0A}", _ => $"préréglage {preset}",
    };

    private static bool Identity(double[,]? m)
    {
        if (m == null) return true;
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                if (Math.Abs(m[r, c] - (r == c ? 1 : 0)) > 0.01) return false;
        return true;
    }

    private static bool IdentityCurve(double[] lut)
    {
        if (lut.Length < 2) return true;
        for (int i = 0; i < lut.Length; i++) if (Math.Abs(lut[i] - i / (double)(lut.Length - 1)) > 0.01) return false;
        return true;
    }

    // ───────────── Gamut (CIE xy) ─────────────
    private static double Area(double[][] t) =>
        Math.Abs((t[1][0] - t[0][0]) * (t[2][1] - t[0][1]) - (t[2][0] - t[0][0]) * (t[1][1] - t[0][1])) / 2;

    /// <summary>Part du gamut de référence couverte par le triangle de l'écran (0..1).</summary>
    public static double Coverage(double[][] panel, double[][] reference)
    {
        if (Area(panel) < 0.01) return 0;
        // Sutherland–Hodgman : le triangle de référence découpé par chaque côté du triangle de l'écran.
        bool ccw = Cross(panel[0], panel[1], panel[2]) > 0;
        var poly = reference.ToList();
        for (int i = 0; i < 3 && poly.Count > 0; i++)
        {
            double[] a = panel[i], b = panel[(i + 1) % 3];
            bool Inside(double[] p) => ccw ? Cross(a, b, p) >= 0 : Cross(a, b, p) <= 0;
            var next = new List<double[]>();
            for (int j = 0; j < poly.Count; j++)
            {
                double[] cur = poly[j], prev = poly[(j + poly.Count - 1) % poly.Count];
                bool ci = Inside(cur), pi = Inside(prev);
                if (ci) { if (!pi) next.Add(Intersect(prev, cur, a, b)); next.Add(cur); }
                else if (pi) next.Add(Intersect(prev, cur, a, b));
            }
            poly = next;
        }
        return poly.Count < 3 ? 0 : PolyArea(poly) / Area(reference);
    }

    private static double Cross(double[] a, double[] b, double[] p) => (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);

    private static double[] Intersect(double[] p1, double[] p2, double[] a, double[] b)
    {
        double a1 = p2[1] - p1[1], b1 = p1[0] - p2[0], c1 = a1 * p1[0] + b1 * p1[1];
        double a2 = b[1] - a[1], b2 = a[0] - b[0], c2 = a2 * a[0] + b2 * a[1];
        double det = a1 * b2 - a2 * b1;
        return Math.Abs(det) < 1e-12 ? p2 : new[] { (b2 * c1 - b1 * c2) / det, (a1 * c2 - a2 * c1) / det };
    }

    private static double PolyArea(List<double[]> p)
    {
        double s = 0;
        for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a[0] * b[1] - b[0] * a[1]; }
        return Math.Abs(s) / 2;
    }
}
